// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#include <exception>
#include <array>
#include <cstring>
#include <memory>
#include <new>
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

    struct UnrefInputStream {
        void operator()(GInputStream* stream) const {
            if (stream != nullptr)
                g_object_unref(stream);
        }
    };

    int ReadCustomSchemeRequestBody(
        void* bodyContext,
        uint8_t* destination,
        uint64_t capacity,
        uint64_t* bytesRead
    ) {
        if (bodyContext == nullptr || destination == nullptr || bytesRead == nullptr
            || capacity > static_cast<uint64_t>(G_MAXSSIZE))
            return 0;

        GError* readError = nullptr;
        gssize read = g_input_stream_read(
            static_cast<GInputStream*>(bodyContext),
            destination,
            static_cast<gsize>(capacity),
            nullptr,
            &readError
        );
        if (read < 0) {
            if (readError != nullptr)
                g_error_free(readError);
            return 0;
        }

        *bytesRead = static_cast<uint64_t>(read);
        return 1;
    }

    typedef struct _InfiniFrameResponseInputStream {
        GInputStream ParentInstance;
        CustomSchemeResponse* Response;
    } InfiniFrameResponseInputStream;

    typedef struct _InfiniFrameResponseInputStreamClass {
        GInputStreamClass ParentClass;
    } InfiniFrameResponseInputStreamClass;

    G_DEFINE_TYPE(
        InfiniFrameResponseInputStream,
        infiniframe_response_input_stream,
        G_TYPE_INPUT_STREAM
    )

    void ReleaseResponseInputStream(InfiniFrameResponseInputStream* stream) {
        if (stream->Response == nullptr)
            return;
        if (stream->Response->OwnerContext != nullptr && stream->Response->Release != nullptr) {
            stream->Response->Release(stream->Response->OwnerContext);
            stream->Response->OwnerContext = nullptr;
        }
        delete stream->Response;
        stream->Response = nullptr;
    }

    gssize ReadResponseInputStream(
        GInputStream* inputStream,
        void* buffer,
        gsize count,
        GCancellable* cancellable,
        GError** error
    ) {
        auto* stream = reinterpret_cast<InfiniFrameResponseInputStream*>(inputStream);
        if (stream->Response == nullptr) {
            g_set_error_literal(error, G_IO_ERROR, G_IO_ERROR_CLOSED, "Custom scheme response stream is closed.");
            return -1;
        }
        if (cancellable != nullptr && g_cancellable_is_cancelled(cancellable)) {
            g_set_error_literal(error, G_IO_ERROR, G_IO_ERROR_CANCELLED, "Custom scheme response was cancelled.");
            return -1;
        }
        if (count == 0)
            return 0;

        uint64_t bytesRead = 0;
        const int succeeded = stream->Response->ReadBody(
            stream->Response->OwnerContext,
            static_cast<uint8_t*>(buffer),
            static_cast<uint64_t>(count),
            &bytesRead
        );
        if (succeeded == 0 || bytesRead > count) {
            g_set_error_literal(error, G_IO_ERROR, G_IO_ERROR_FAILED, "Could not read the custom scheme response stream.");
            return -1;
        }
        return static_cast<gssize>(bytesRead);
    }

    gboolean CloseResponseInputStream(GInputStream* inputStream, GCancellable*, GError**) {
        ReleaseResponseInputStream(reinterpret_cast<InfiniFrameResponseInputStream*>(inputStream));
        return TRUE;
    }

    void FinalizeResponseInputStream(GObject* object) {
        ReleaseResponseInputStream(reinterpret_cast<InfiniFrameResponseInputStream*>(object));
        G_OBJECT_CLASS(infiniframe_response_input_stream_parent_class)->finalize(object);
    }

    void infiniframe_response_input_stream_class_init(InfiniFrameResponseInputStreamClass* classData) {
        auto* inputStreamClass = G_INPUT_STREAM_CLASS(classData);
        inputStreamClass->read_fn = ReadResponseInputStream;
        inputStreamClass->close_fn = CloseResponseInputStream;
        G_OBJECT_CLASS(classData)->finalize = FinalizeResponseInputStream;
    }

    void infiniframe_response_input_stream_init(InfiniFrameResponseInputStream* stream) {
        stream->Response = nullptr;
    }

    GInputStream* CreateResponseInputStream(const CustomSchemeResponse& response) {
        auto* stream = static_cast<InfiniFrameResponseInputStream*>(
            g_object_new(infiniframe_response_input_stream_get_type(), nullptr)
        );
        if (stream == nullptr)
            return nullptr;
        stream->Response = new (std::nothrow) CustomSchemeResponse(response);
        if (stream->Response == nullptr) {
            g_object_unref(stream);
            return nullptr;
        }
        return G_INPUT_STREAM(stream);
    }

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

            std::unique_ptr<GInputStream, UnrefInputStream> requestBodyStream(
                webkit_uri_scheme_request_get_http_body(request)
            );
            goffset knownBodyLength = requestHeaders != nullptr
                ? soup_message_headers_get_content_length(requestHeaders)
                : -1;
            uint64_t requestBodyLength = requestBodyStream == nullptr
                ? 0
                : knownBodyLength >= 0
                    ? static_cast<uint64_t>(knownBodyLength)
                    : CustomSchemeRequest::UnknownBodyLength;

            const char* requestMethod = method != nullptr ? method : "GET";
            CustomSchemeRequest managedRequest{
                .StructSize = sizeof(CustomSchemeRequest),
                .AbiVersion = CustomSchemeRequest::CurrentAbiVersion,
                .UriUtf8 = uri,
                .MethodUtf8 = requestMethod,
                .Headers = abiHeaders.empty() ? nullptr : abiHeaders.data(),
                .HeaderCount = static_cast<uint32_t>(abiHeaders.size()),
                .Body = nullptr,
                .BodyLength = requestBodyLength,
                .ReadBody = requestBodyStream != nullptr
                    ? gtk_webkit::ReadCustomSchemeRequestBody
                    : nullptr,
                .BodyContext = requestBodyStream.get()
            };
            CustomSchemeResponse managedResponse{};
            const int handled = webResourceRequestedCallback(&managedRequest, &managedResponse);
            infiniframe::CustomSchemeResponseLease responseLease(managedResponse);
            if (handled == 0) {
                FinishCustomSchemeError(request, G_IO_ERROR_NOT_FOUND, "Custom scheme resource was not found.");
                return;
            }
            if (!infiniframe::IsValidCustomSchemeResponse(managedResponse)) {
                FinishCustomSchemeError(
                    request, G_IO_ERROR_FAILED, "Custom scheme handler returned an invalid response."
                    );
                return;
            }

            GInputStream* stream = nullptr;
            gint64 responseLength = -1;
            if (managedResponse.BodyKind == static_cast<uint32_t>(CustomSchemeBodyKind::Stream)) {
                if (managedResponse.ContentLength != CustomSchemeResponse::UnknownContentLength) {
                    if (managedResponse.ContentLength > static_cast<uint64_t>(G_MAXINT64)) {
                        FinishCustomSchemeError(request, G_IO_ERROR_FAILED, "Custom scheme response length is invalid.");
                        return;
                    }
                    responseLength = static_cast<gint64>(managedResponse.ContentLength);
                }
                stream = gtk_webkit::CreateResponseInputStream(managedResponse);
                if (stream == nullptr) {
                    FinishCustomSchemeError(request, G_IO_ERROR_FAILED, "Could not create custom scheme response stream.");
                    return;
                }
                responseLease.TransferOwnership();
            }
            else {
                // GBytes copies producer-owned memory, so a buffered response can be released at callback exit.
                GBytes* bytes = g_bytes_new(
                    managedResponse.Body,
                    static_cast<gsize>(managedResponse.ContentLength)
                );
                if (bytes == nullptr) {
                    FinishCustomSchemeError(request, G_IO_ERROR_FAILED, "Could not copy custom scheme response data.");
                    return;
                }
                stream = g_memory_input_stream_new_from_bytes(bytes);
                g_bytes_unref(bytes);
                responseLength = static_cast<gint64>(managedResponse.ContentLength);
            }
            if (stream == nullptr) {
                FinishCustomSchemeError(request, G_IO_ERROR_FAILED, "Could not create custom scheme response stream.");
                return;
            }

            WebKitURISchemeResponse* response = webkit_uri_scheme_response_new(stream, responseLength);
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
