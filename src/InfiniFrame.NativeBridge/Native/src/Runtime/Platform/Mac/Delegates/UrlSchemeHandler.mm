// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#import "UrlSchemeHandler.h"
#import <WebKit/WKURLSchemeTask.h>

#include "../MacDiagnostics.h"
#include "Runtime/Internal/WebView/CustomSchemeResponse.h"

#include <algorithm>
#include <array>
#include <cstring>
#include <limits>
#include <string>
#include <utility>
#include <vector>
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
struct CocoaRequestBodyContext {
    NSData* Data;
    NSUInteger DataOffset;
    NSInputStream* Stream;
};

static int ReadCocoaCustomSchemeRequestBody(
    void* bodyContext,
    uint8_t* destination,
    uint64_t capacity,
    uint64_t* bytesRead
) {
    if (bodyContext == nullptr || destination == nullptr || bytesRead == nullptr
        || capacity > static_cast<uint64_t>(std::numeric_limits<NSUInteger>::max()))
        return 0;

    auto* context = static_cast<CocoaRequestBodyContext*>(bodyContext);
    if (context->Data != nil) {
        NSUInteger remaining = [context->Data length] - context->DataOffset;
        NSUInteger count = std::min(static_cast<NSUInteger>(capacity), remaining);
        if (count > 0) {
            const auto* bodyBytes = static_cast<const uint8_t*>([context->Data bytes]);
            std::memcpy(destination, bodyBytes + context->DataOffset, count);
            context->DataOffset += count;
        }
        *bytesRead = static_cast<uint64_t>(count);
        return 1;
    }

    if (context->Stream == nil) {
        *bytesRead = 0;
        return 1;
    }
    NSInteger count = [context->Stream read:destination maxLength:static_cast<NSUInteger>(capacity)];
    if (count < 0)
        return 0;
    *bytesRead = static_cast<uint64_t>(count);
    return 1;
}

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

    NSData* bodyData = [nativeRequest HTTPBody];
    NSInputStream* requestBodyStream = bodyData == nil ? [nativeRequest HTTPBodyStream] : nil;
    if (requestBodyStream != nil)
        [requestBodyStream open];
    CocoaRequestBodyContext requestBodyContext{bodyData, 0, requestBodyStream};
    uint64_t requestBodyLength = bodyData != nil
        ? static_cast<uint64_t>([bodyData length])
        : requestBodyStream != nil ? CustomSchemeRequest::UnknownBodyLength : 0;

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
            nullptr,
            requestBodyLength,
            (bodyData != nil || requestBodyStream != nil)
                ? ReadCocoaCustomSchemeRequestBody
                : nullptr,
            (bodyData != nil || requestBodyStream != nil) ? &requestBodyContext : nullptr
        };
        handled = handler(&request, &managedResponse);
    }
    if (requestBodyStream != nil)
        [requestBodyStream close];
    infiniframe::CustomSchemeResponseLease responseLease(managedResponse);
    bool valid = handled != 0 && infiniframe::IsValidCustomSchemeResponse(managedResponse);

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
    if (valid && managedResponse.BodyKind == static_cast<uint32_t>(CustomSchemeBodyKind::Stream)) {
        std::array<uint8_t, 64 * 1024> bodyBuffer{};
        uint64_t totalBytes = 0;
        while (true) {
            @synchronized (self) {
                if (![activeTasks containsObject:urlSchemeTask])
                    return;
            }

            uint64_t bytesRead = 0;
            const int readSucceeded = managedResponse.ReadBody(
                managedResponse.OwnerContext,
                bodyBuffer.data(),
                bodyBuffer.size(),
                &bytesRead
            );
            if (readSucceeded == 0 || bytesRead > bodyBuffer.size()) {
                NSError* readError = [NSError errorWithDomain:NSURLErrorDomain code:NSURLErrorNetworkConnectionLost userInfo:nil];
                @synchronized (self) {
                    if ([activeTasks containsObject:urlSchemeTask])
                        [urlSchemeTask didFailWithError:readError];
                    [activeTasks removeObject:urlSchemeTask];
                }
                return;
            }
            if (bytesRead == 0)
                break;

            totalBytes += bytesRead;
            if (managedResponse.ContentLength != CustomSchemeResponse::UnknownContentLength
                && totalBytes > managedResponse.ContentLength) {
                NSError* lengthError = [NSError errorWithDomain:NSURLErrorDomain code:NSURLErrorDataLengthExceedsMaximum userInfo:nil];
                @synchronized (self) {
                    if ([activeTasks containsObject:urlSchemeTask])
                        [urlSchemeTask didFailWithError:lengthError];
                    [activeTasks removeObject:urlSchemeTask];
                }
                return;
            }

            // NSData copies this one bounded chunk; the response stream remains owned until completion.
            NSData* chunk = [NSData dataWithBytes:bodyBuffer.data() length:static_cast<NSUInteger>(bytesRead)];
            @synchronized (self) {
                if (![activeTasks containsObject:urlSchemeTask])
                    return;
                [urlSchemeTask didReceiveData:chunk];
            }
        }

        if (managedResponse.ContentLength != CustomSchemeResponse::UnknownContentLength
            && totalBytes != managedResponse.ContentLength) {
            NSError* lengthError = [NSError errorWithDomain:NSURLErrorDomain code:NSURLErrorDataLengthExceedsMaximum userInfo:nil];
            @synchronized (self) {
                if ([activeTasks containsObject:urlSchemeTask])
                    [urlSchemeTask didFailWithError:lengthError];
                [activeTasks removeObject:urlSchemeTask];
            }
            return;
        }
    }
    else if (valid && managedResponse.ContentLength > 0) {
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
