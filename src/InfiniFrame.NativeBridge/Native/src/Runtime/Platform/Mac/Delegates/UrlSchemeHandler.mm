// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#import "UrlSchemeHandler.h"
#import <WebKit/WKURLSchemeTask.h>

#include "../MacDiagnostics.h"
#include "Runtime/Internal/WebView/CustomSchemeResponse.h"

#include <array>
#include <string>
#include <utility>
#include <vector>
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
@implementation UrlSchemeHandler : NSObject

- (id)init
{
    self = [super init];
    if (self != nil)
        activeTasks = [[NSMutableSet alloc] init];
    return self;
}

- (void)dealloc
{
    [self invalidate];
    [activeTasks release];
    [super dealloc];
}

- (void)invalidate
{
    @synchronized (self) {
        requestHandler = nullptr;
        [activeTasks removeAllObjects];
    }
}

- (void)webView:(WKWebView *)webView startURLSchemeTask:(id <WKURLSchemeTask>)urlSchemeTask
{
    NSURLRequest *nativeRequest = [urlSchemeTask request];
    NSURL *url = [nativeRequest URL];
    if (url == nil) {
        NSError* error = [NSError errorWithDomain:NSURLErrorDomain code:NSURLErrorBadURL userInfo:nil];
        [urlSchemeTask didFailWithError:error];
        return;
    }

    @synchronized (self) {
        [activeTasks addObject:urlSchemeTask];
    }

    auto finishWithStatus = [&](NSInteger statusCode) {
        NSDictionary* errorHeaders = @{@"Content-Type": @"text/plain; charset=utf-8"};
        NSHTTPURLResponse* errorResponse = [[NSHTTPURLResponse alloc]
            initWithURL:url statusCode:statusCode HTTPVersion:@"HTTP/1.1" headerFields:errorHeaders];
        [urlSchemeTask didReceiveResponse:errorResponse];
        [urlSchemeTask didFinish];
        [errorResponse release];
        @synchronized (self) {
            [activeTasks removeObject:urlSchemeTask];
        }
    };

    std::string uriUtf8([url.absoluteString UTF8String]);
    NSString* methodString = [nativeRequest HTTPMethod] ?: @"GET";
    std::string methodUtf8([methodString UTF8String]);
    NSMutableArray<NSString*>* headerNames = [NSMutableArray array];
    NSMutableArray<NSString*>* headerValues = [NSMutableArray array];
    NSDictionary* nativeHeaders = [nativeRequest allHTTPHeaderFields] ?: @{};
    for (id key in nativeHeaders) {
        id value = [nativeHeaders objectForKey:key];
        if (![key isKindOfClass:[NSString class]] || ![value isKindOfClass:[NSString class]])
            continue;
        [headerNames addObject:key];
        [headerValues addObject:value];
    }
    if ([headerNames count] > infiniframe::MaxCustomSchemeRequestHeaders) {
        finishWithStatus(431);
        return;
    }

    std::vector<std::string> requestHeaderNames;
    std::vector<std::string> requestHeaderValues;
    requestHeaderNames.reserve([headerNames count]);
    requestHeaderValues.reserve([headerValues count]);
    for (NSUInteger index = 0; index < [headerNames count]; ++index) {
        requestHeaderNames.emplace_back([[headerNames objectAtIndex:index] UTF8String]);
        requestHeaderValues.emplace_back([[headerValues objectAtIndex:index] UTF8String]);
    }
    std::size_t totalHeaderBytes = 0;
    for (std::size_t index = 0; index < requestHeaderNames.size(); ++index)
        totalHeaderBytes += requestHeaderNames[index].size() + requestHeaderValues[index].size();
    if (totalHeaderBytes > CustomSchemeRequest::MaxHeaderBytes) {
        finishWithStatus(431);
        return;
    }
    std::vector<CustomSchemeHeader> requestHeaders;
    requestHeaders.reserve(requestHeaderNames.size());
    for (std::size_t index = 0; index < requestHeaderNames.size(); ++index)
        requestHeaders.push_back({requestHeaderNames[index].c_str(), requestHeaderValues[index].c_str()});

    std::vector<uint8_t> requestBody;
    NSData* bodyData = [nativeRequest HTTPBody];
    if (bodyData != nil) {
        if ([bodyData length] > infiniframe::MaxCustomSchemeRequestBodyBytes) {
            finishWithStatus(413);
            return;
        }
        if ([bodyData length] > 0) {
            const auto* bodyBytes = static_cast<const uint8_t*>([bodyData bytes]);
            requestBody.assign(bodyBytes, bodyBytes + [bodyData length]);
        }
    }
    else if ([nativeRequest HTTPBodyStream] != nil) {
        NSInputStream* bodyStream = [nativeRequest HTTPBodyStream];
        [bodyStream open];
        std::array<uint8_t, 8192> bodyBuffer{};
        bool bodyTooLarge = false;
        bool bodyReadFailed = false;
        while (true) {
            NSInteger bytesRead = [bodyStream read:bodyBuffer.data() maxLength:bodyBuffer.size()];
            if (bytesRead < 0) {
                bodyReadFailed = true;
                break;
            }
            if (bytesRead == 0)
                break;
            if (requestBody.size() + static_cast<std::size_t>(bytesRead)
                > infiniframe::MaxCustomSchemeRequestBodyBytes) {
                bodyTooLarge = true;
                break;
            }
            requestBody.insert(requestBody.end(), bodyBuffer.begin(), bodyBuffer.begin() + bytesRead);
        }
        [bodyStream close];
        if (bodyReadFailed) {
            finishWithStatus(400);
            return;
        }
        if (bodyTooLarge) {
            finishWithStatus(413);
            return;
        }
    }

    CustomSchemeResponse managedResponse{};
    int handled = 0;
    WebResourceRequestedCallback handler = nullptr;
    @synchronized (self) {
        handler = requestHandler;
    }
    if (handler != nullptr) {
        // Do not hold the handler lock across managed code. The managed callback
        // may synchronously close the window and invalidate this handler.
        infiniframe::macos::NativeCallbackScope callbackScope;
        CustomSchemeRequest request{
            static_cast<uint32_t>(sizeof(CustomSchemeRequest)),
            CustomSchemeRequest::CurrentAbiVersion,
            uriUtf8.c_str(),
            methodUtf8.c_str(),
            requestHeaders.empty() ? nullptr : requestHeaders.data(),
            static_cast<uint32_t>(requestHeaders.size()),
            requestBody.empty() ? nullptr : requestBody.data(),
            static_cast<uint64_t>(requestBody.size())
        };
        handled = handler(&request, &managedResponse);
    }
    infiniframe::CustomSchemeResponseLease responseLease(managedResponse);
    bool valid = handled != 0 && infiniframe::IsValidBufferedCustomSchemeResponse(managedResponse);

    NSInteger statusCode = valid ? static_cast<NSInteger>(managedResponse.StatusCode) : 404;
    NSString* nsContentType = valid
        ? [NSString stringWithUTF8String:managedResponse.ContentTypeUtf8]
        : @"application/octet-stream";
    if (nsContentType == nil) {
        valid = false;
        statusCode = 500;
        nsContentType = @"application/octet-stream";
    }

    NSMutableDictionary* headers = [NSMutableDictionary dictionaryWithDictionary:@{
        @"Content-Type" : nsContentType,
        @"Cache-Control": @"no-cache"
    }];
    std::vector<std::pair<std::string, std::string>> responseHeaders;
    if (valid) {
        responseHeaders = infiniframe::ParseCustomSchemeResponseHeaders(managedResponse.HeadersUtf8);
        if (managedResponse.HeadersUtf8[0] != '\0' && responseHeaders.empty()) {
            valid = false;
            statusCode = 500;
        }
    }
    for (const auto& [headerName, headerValue] : responseHeaders) {
        NSString* name = [NSString stringWithUTF8String:headerName.c_str()];
        NSString* value = [NSString stringWithUTF8String:headerValue.c_str()];
        if (name != nil && value != nil) {
            id previous = [headers objectForKey:name];
            if ([previous isKindOfClass:[NSString class]])
                [headers setObject:[NSString stringWithFormat:@"%@, %@", previous, value] forKey:name];
            else
                [headers setObject:value forKey:name];
        }
    }
    NSHTTPURLResponse *response = [[NSHTTPURLResponse alloc] initWithURL:url statusCode:statusCode HTTPVersion:nil headerFields:headers];
    @synchronized (self) {
        if (![activeTasks containsObject:urlSchemeTask]) {
            [response release];
            return;
        }
        [urlSchemeTask didReceiveResponse:response];
    }
    [response release];
    if (valid && managedResponse.ContentLength > 0) {
        // dataWithBytes copies producer-owned memory before the release callback runs.
        @synchronized (self) {
            if ([activeTasks containsObject:urlSchemeTask])
            [urlSchemeTask didReceiveData:[NSData dataWithBytes:managedResponse.Body
                                                        length:static_cast<NSUInteger>(managedResponse.ContentLength)]];
        }
    }
    @synchronized (self) {
        if ([activeTasks containsObject:urlSchemeTask])
            [urlSchemeTask didFinish];
        [activeTasks removeObject:urlSchemeTask];
    }
}

- (void)webView:(WKWebView *)webView stopURLSchemeTask:(id <WKURLSchemeTask>)urlSchemeTask
{
    @synchronized (self) {
        [activeTasks removeObject:urlSchemeTask];
    }
}

@end
