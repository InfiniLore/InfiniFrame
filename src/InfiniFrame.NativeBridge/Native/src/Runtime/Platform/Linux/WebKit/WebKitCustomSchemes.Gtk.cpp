// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#include <exception>
#include <array>
#include <cstring>
#include <string>
#include <utility>
#include <vector>

#include <gio/gio.h>

#include "Runtime/Platform/Linux/Window.Gtk.Internal.h"
#include "Runtime/Platform/Linux/WebKit/WebKit.Gtk.Internal.h"
#include "Runtime/Internal/WebView/CustomSchemeResponse.h"
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
namespace gtk_webkit {
    void FinishCustomSchemeError(WebKitURISchemeRequest* request, const GIOErrorEnum code, const char* message);

    struct RequestHeaderAccumulator {
        std::vector<std::pair<std::string, std::string>> Headers;
        std::size_t TotalBytes = 0;
        bool TooMany = false;
    };

    void CopyRequestHeader(const char* name, const char* value, gpointer userData) {
        if (name == nullptr || value == nullptr || userData == nullptr)
            return;
        auto* accumulator = static_cast<RequestHeaderAccumulator*>(userData);
        if (accumulator->Headers.size() >= infiniframe::MaxCustomSchemeRequestHeaders) {
            accumulator->TooMany = true;
            return;
        }
        accumulator->TotalBytes += std::strlen(name) + std::strlen(value);
        if (accumulator->TotalBytes > CustomSchemeRequest::MaxHeaderBytes) {
            accumulator->TooMany = true;
            return;
        }
        accumulator->Headers.emplace_back(name, value);
    }

    void FinishCustomSchemeStatus(
        WebKitURISchemeRequest* request,
        guint status,
        const char* reason
    ) {
        GInputStream* stream = g_memory_input_stream_new();
        if (stream == nullptr) {
            FinishCustomSchemeError(request, G_IO_ERROR_FAILED, "Could not create an empty response stream.");
            return;
        }

        WebKitURISchemeResponse* response = webkit_uri_scheme_response_new(stream, 0);
        g_object_unref(stream);
        if (response == nullptr) {
            FinishCustomSchemeError(request, G_IO_ERROR_FAILED, "Could not create a custom scheme response.");
            return;
        }

        webkit_uri_scheme_response_set_status(response, status, reason);
        webkit_uri_scheme_response_set_content_type(response, "text/plain; charset=utf-8");
        webkit_uri_scheme_request_finish_with_response(request, response);
        g_object_unref(response);
    }

    void FinishCustomSchemeError(WebKitURISchemeRequest* request, const GIOErrorEnum code, const char* message) {
        if (request == nullptr)
            return;

        GError* error = g_error_new_literal(G_IO_ERROR, code, message);
        webkit_uri_scheme_request_finish_error(request, error);
        g_error_free(error);
    }

    void HandleCustomSchemeRequest(WebKitURISchemeRequest* request, const gpointer user_data) {
        try {
            WebResourceRequestedCallback webResourceRequestedCallback =
                reinterpret_cast<WebResourceRequestedCallback>(user_data);
            if (webResourceRequestedCallback == nullptr) {
                FinishCustomSchemeError(request, G_IO_ERROR_NOT_SUPPORTED, "No custom scheme handler is registered.");
                return;
            }

            const gchar* uri = webkit_uri_scheme_request_get_uri(request);
            const gchar* method = webkit_uri_scheme_request_get_http_method(request);
            RequestHeaderAccumulator headerAccumulator;
            SoupMessageHeaders* requestHeaders = webkit_uri_scheme_request_get_http_headers(request);
            if (requestHeaders != nullptr)
                soup_message_headers_foreach(requestHeaders, CopyRequestHeader, &headerAccumulator);
            if (headerAccumulator.TooMany) {
                FinishCustomSchemeStatus(request, 431, "Request Header Fields Too Large");
                return;
            }

            std::vector<CustomSchemeHeader> abiHeaders;
            abiHeaders.reserve(headerAccumulator.Headers.size());
            for (const auto& [name, value] : headerAccumulator.Headers)
                abiHeaders.push_back({name.c_str(), value.c_str()});

            std::vector<uint8_t> requestBody;
            GInputStream* requestBodyStream = webkit_uri_scheme_request_get_http_body(request);
            if (requestBodyStream != nullptr) {
                std::array<uint8_t, 8192> buffer{};
                while (true) {
                    GError* readError = nullptr;
                    gssize bytesRead = g_input_stream_read(
                        requestBodyStream, buffer.data(), buffer.size(), nullptr, &readError
                    );
                    if (bytesRead < 0) {
                        if (readError != nullptr)
                            g_error_free(readError);
                        g_object_unref(requestBodyStream);
                        FinishCustomSchemeStatus(request, 400, "Could Not Read Request Body");
                        return;
                    }
                    if (bytesRead == 0)
                        break;
                    if (requestBody.size() + static_cast<std::size_t>(bytesRead)
                        > infiniframe::MaxCustomSchemeRequestBodyBytes) {
                        g_object_unref(requestBodyStream);
                        FinishCustomSchemeStatus(request, 413, "Request Entity Too Large");
                        return;
                    }
                    requestBody.insert(
                        requestBody.end(),
                        buffer.begin(),
                        buffer.begin() + bytesRead
                    );
                }
                g_object_unref(requestBodyStream);
            }

            const char* requestMethod = method != nullptr ? method : "GET";
            CustomSchemeRequest managedRequest{
                .StructSize = sizeof(CustomSchemeRequest),
                .AbiVersion = CustomSchemeRequest::CurrentAbiVersion,
                .UriUtf8 = uri,
                .MethodUtf8 = requestMethod,
                .Headers = abiHeaders.empty() ? nullptr : abiHeaders.data(),
                .HeaderCount = static_cast<uint32_t>(abiHeaders.size()),
                .Body = requestBody.empty() ? nullptr : requestBody.data(),
                .BodyLength = static_cast<uint64_t>(requestBody.size())
            };
            CustomSchemeResponse managedResponse{};
            const int handled = webResourceRequestedCallback(&managedRequest, &managedResponse);
            infiniframe::CustomSchemeResponseLease responseLease(managedResponse);
            if (handled == 0) {
                FinishCustomSchemeError(request, G_IO_ERROR_NOT_FOUND, "Custom scheme resource was not found.");
                return;
            }
            if (!infiniframe::IsValidBufferedCustomSchemeResponse(managedResponse)) {
                FinishCustomSchemeError(
                    request, G_IO_ERROR_FAILED, "Custom scheme handler returned an invalid response."
                    );
                return;
            }

            // GBytes copies producer-owned memory. The producer can therefore be released immediately after finish.
            GBytes* bytes = g_bytes_new(managedResponse.Body, static_cast<gsize>(managedResponse.ContentLength));
            if (bytes == nullptr) {
                FinishCustomSchemeError(request, G_IO_ERROR_FAILED, "Could not copy custom scheme response data.");
                return;
            }
            GInputStream* stream = g_memory_input_stream_new_from_bytes(bytes);
            g_bytes_unref(bytes);
            if (stream == nullptr) {
                FinishCustomSchemeError(request, G_IO_ERROR_FAILED, "Could not create custom scheme response stream.");
                return;
            }

            WebKitURISchemeResponse* response = webkit_uri_scheme_response_new(
                stream, static_cast<gint64>(managedResponse.ContentLength));
            if (response == nullptr) {
                g_object_unref(stream);
                FinishCustomSchemeError(request, G_IO_ERROR_FAILED, "Could not create a custom scheme response.");
                return;
            }
            webkit_uri_scheme_response_set_status(
                response,
                static_cast<guint>(managedResponse.StatusCode),
                managedResponse.ReasonPhraseUtf8
            );
            std::vector<std::pair<std::string, std::string>> responseHeaders =
                infiniframe::ParseCustomSchemeResponseHeaders(managedResponse.HeadersUtf8);
            if (managedResponse.HeadersUtf8[0] != '\0'
                && responseHeaders.empty()) {
                g_object_unref(response);
                g_object_unref(stream);
                FinishCustomSchemeError(request, G_IO_ERROR_FAILED, "Custom scheme response headers are invalid.");
                return;
            }
            SoupMessageHeaders* soupHeaders = soup_message_headers_new(SOUP_MESSAGE_HEADERS_RESPONSE);
            if (soupHeaders == nullptr) {
                g_object_unref(response);
                g_object_unref(stream);
                FinishCustomSchemeError(request, G_IO_ERROR_FAILED, "Could not create response headers.");
                return;
            }
            soup_message_headers_append(soupHeaders, "Content-Type", managedResponse.ContentTypeUtf8);
            for (const auto& [name, value] : responseHeaders)
                soup_message_headers_append(soupHeaders, name.c_str(), value.c_str());
            webkit_uri_scheme_response_set_http_headers(response, soupHeaders);
            webkit_uri_scheme_request_finish_with_response(request, response);
            g_object_unref(response);
            g_object_unref(stream);
        } catch (const std::exception& ex) {
            g_warning("[InfiniFrame/Linux] custom-scheme-request failed: %s", ex.what());
            FinishCustomSchemeError(request, G_IO_ERROR_FAILED, "Custom scheme handler failed.");
        } catch (...) {
            g_warning("[InfiniFrame/Linux] custom-scheme-request failed with an unknown native exception.");
            FinishCustomSchemeError(request, G_IO_ERROR_FAILED, "Custom scheme handler failed.");
        }
    }
}

void InfiniFrameWindow::Impl::AddCustomSchemeHandlers() {
    if (common._customSchemeCallback == nullptr || _webContext == nullptr)
        return;

    WebKitSecurityManager* securityManager = webkit_web_context_get_security_manager(_webContext);
    for (const auto& value : common._customSchemeNames) {
        const auto schemeOptions = common._customSchemeRegistrationOptions.find(value);
        if (securityManager != nullptr && schemeOptions != common._customSchemeRegistrationOptions.end()) {
            if (schemeOptions->second.TreatAsSecure)
                webkit_security_manager_register_uri_scheme_as_secure(securityManager, value.c_str());
            if (schemeOptions->second.EnableCors)
                webkit_security_manager_register_uri_scheme_as_cors_enabled(securityManager, value.c_str());
        }

        webkit_web_context_register_uri_scheme(
            _webContext, value.c_str(),
            reinterpret_cast<WebKitURISchemeRequestCallback>(gtk_webkit::HandleCustomSchemeRequest),
            reinterpret_cast<void*>(common._customSchemeCallback), nullptr
            );
    }
}
