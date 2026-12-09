// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#include <WebView2EnvironmentOptions.h>
#include <algorithm>
#include <array>
#include <atomic>
#include <cstring>
#include <limits>
#include <new>
#include <string>
#include <utility>
#include <vector>

#include "Runtime/Platform/Windows/Window.Win32.Context.h"
#include "Runtime/Internal/WebView/CustomSchemeResponse.h"
#include "Runtime/Internal/Interop/Types/InfiniFrameWindowInitParams.h"
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
using namespace Microsoft::WRL;

namespace {
    int ReadWebView2RequestBody(
        void* bodyContext,
        uint8_t* destination,
        uint64_t capacity,
        uint64_t* bytesRead
    ) {
        if (bodyContext == nullptr || destination == nullptr || bytesRead == nullptr
            || capacity > std::numeric_limits<ULONG>::max())
            return 0;

        ULONG read = 0;
        const HRESULT status = static_cast<IStream*>(bodyContext)->Read(
            destination,
            static_cast<ULONG>(capacity),
            &read
        );
        if (FAILED(status))
            return 0;

        *bytesRead = read;
        return 1;
    }

    class ManagedCustomSchemeResponseStream final : public IStream {
        public:
        explicit ManagedCustomSchemeResponseStream(const CustomSchemeResponse& response) :
            _response(response) {}

        HRESULT STDMETHODCALLTYPE QueryInterface(REFIID interfaceId, void** result) override {
            if (result == nullptr)
                return E_POINTER;
            *result = nullptr;
            if (interfaceId == IID_IUnknown || interfaceId == IID_ISequentialStream || interfaceId == IID_IStream) {
                *result = static_cast<IStream*>(this);
                AddRef();
                return S_OK;
            }
            return E_NOINTERFACE;
        }

        ULONG STDMETHODCALLTYPE AddRef() override {
            return ++_referenceCount;
        }

        ULONG STDMETHODCALLTYPE Release() override {
            ULONG references = --_referenceCount;
            if (references == 0) {
                ReleaseOwner();
                delete this;
            }
            return references;
        }

        HRESULT STDMETHODCALLTYPE Read(void* buffer, ULONG bytesToRead, ULONG* bytesRead) override {
            if (bytesRead != nullptr)
                *bytesRead = 0;
            if (bytesToRead == 0)
                return S_OK;
            if (buffer == nullptr || _response.ReadBody == nullptr || _response.OwnerContext == nullptr)
                return E_POINTER;

            uint64_t read = 0;
            if (_response.ReadBody(_response.OwnerContext, static_cast<uint8_t*>(buffer), bytesToRead, &read) == 0
                || read > bytesToRead)
                return E_FAIL;

            _position += read;
            if (bytesRead != nullptr)
                *bytesRead = static_cast<ULONG>(read);
            return read == bytesToRead ? S_OK : S_FALSE;
        }

        HRESULT STDMETHODCALLTYPE Write(const void*, ULONG, ULONG*) override { return STG_E_ACCESSDENIED; }

        HRESULT STDMETHODCALLTYPE Seek(LARGE_INTEGER move, DWORD origin, ULARGE_INTEGER* newPosition) override {
            if (origin == STREAM_SEEK_CUR && move.QuadPart == 0) {
                if (newPosition != nullptr)
                    newPosition->QuadPart = _position;
                return S_OK;
            }
            if (origin == STREAM_SEEK_SET && move.QuadPart >= 0
                && static_cast<uint64_t>(move.QuadPart) == _position) {
                if (newPosition != nullptr)
                    newPosition->QuadPart = _position;
                return S_OK;
            }
            return STG_E_INVALIDFUNCTION;
        }

        HRESULT STDMETHODCALLTYPE SetSize(ULARGE_INTEGER) override { return STG_E_ACCESSDENIED; }

        HRESULT STDMETHODCALLTYPE CopyTo(
            IStream* destination,
            ULARGE_INTEGER bytesToCopy,
            ULARGE_INTEGER* bytesRead,
            ULARGE_INTEGER* bytesWritten
        ) override {
            if (destination == nullptr)
                return STG_E_INVALIDPOINTER;
            if (bytesRead != nullptr)
                bytesRead->QuadPart = 0;
            if (bytesWritten != nullptr)
                bytesWritten->QuadPart = 0;

            std::array<uint8_t, 64 * 1024> buffer{};
            uint64_t totalRead = 0;
            uint64_t totalWritten = 0;
            while (totalRead < bytesToCopy.QuadPart) {
                ULONG requested = static_cast<ULONG>(std::min<uint64_t>(
                    buffer.size(),
                    bytesToCopy.QuadPart - totalRead
                ));
                ULONG read = 0;
                HRESULT readResult = Read(buffer.data(), requested, &read);
                totalRead += read;
                if (read > 0) {
                    ULONG written = 0;
                    HRESULT writeResult = destination->Write(buffer.data(), read, &written);
                    totalWritten += written;
                    if (FAILED(writeResult))
                        return writeResult;
                    if (written != read)
                        return STG_E_MEDIUMFULL;
                }
                if (FAILED(readResult))
                    return readResult;
                if (readResult == S_FALSE)
                    break;
            }

            if (bytesRead != nullptr)
                bytesRead->QuadPart = totalRead;
            if (bytesWritten != nullptr)
                bytesWritten->QuadPart = totalWritten;
            return totalRead == bytesToCopy.QuadPart ? S_OK : S_FALSE;
        }

        HRESULT STDMETHODCALLTYPE Commit(DWORD) override { return S_OK; }
        HRESULT STDMETHODCALLTYPE Revert() override { return STG_E_REVERTED; }
        HRESULT STDMETHODCALLTYPE LockRegion(ULARGE_INTEGER, ULARGE_INTEGER, DWORD) override { return STG_E_INVALIDFUNCTION; }
        HRESULT STDMETHODCALLTYPE UnlockRegion(ULARGE_INTEGER, ULARGE_INTEGER, DWORD) override { return STG_E_INVALIDFUNCTION; }

        HRESULT STDMETHODCALLTYPE Stat(STATSTG* statistics, DWORD) override {
            if (statistics == nullptr)
                return E_POINTER;
            std::memset(statistics, 0, sizeof(*statistics));
            statistics->type = STGTY_STREAM;
            if (_response.ContentLength != CustomSchemeResponse::UnknownContentLength)
                statistics->cbSize.QuadPart = _response.ContentLength;
            statistics->grfMode = STGM_READ;
            return S_OK;
        }

        HRESULT STDMETHODCALLTYPE Clone(IStream**) override { return E_NOTIMPL; }

        private:
        void ReleaseOwner() noexcept {
            if (_response.OwnerContext != nullptr && _response.Release != nullptr) {
                _response.Release(_response.OwnerContext);
                _response.OwnerContext = nullptr;
            }
        }

        std::atomic<ULONG> _referenceCount{1};
        CustomSchemeResponse _response;
        uint64_t _position = 0;
    };
}

bool InfiniFrameWindow::RegisterCustomSchemesOnOptions(ICoreWebView2EnvironmentOptions* options) {
    bool requiresCustomSchemeRegistration = std::any_of(
        m_impl->common._customSchemeRegistrationOptions.begin(),
        m_impl->common._customSchemeRegistrationOptions.end(),
        [](const auto& entry) {
            const auto& schemeOptions = entry.second;
            return schemeOptions.HasAuthorityComponent || schemeOptions.TreatAsSecure
                || schemeOptions.EnableCors || !schemeOptions.AllowedOrigins.empty();
        }
        );
    bool appSchemeRegistrationSupported = false;

    // Register custom schemes with WebView2 so top-level navigations like app://... are allowed.
    if (!m_impl->common._customSchemeNames.empty()) {
        wil::com_ptr<ICoreWebView2EnvironmentOptions4> options4;
        if (SUCCEEDED(options->QueryInterface(IID_PPV_ARGS(&options4))) && options4) {
            appSchemeRegistrationSupported = true;
            std::vector<wil::com_ptr<ICoreWebView2CustomSchemeRegistration>> registrations;
            registrations.reserve(m_impl->common._customSchemeNames.size());

            for (const auto& schemeName : m_impl->common._customSchemeNames) {
                auto registration = Microsoft::WRL::Make<CoreWebView2CustomSchemeRegistration>(schemeName.c_str());
                if (!registration)
                    continue;

                const std::string schemeUtf8 = WideToUtf8(schemeName.c_str());
                const auto schemeOptions = m_impl->common._customSchemeRegistrationOptions.find(schemeUtf8);
                if (schemeOptions != m_impl->common._customSchemeRegistrationOptions.end()) {
                    registration->put_HasAuthorityComponent(
                        schemeOptions->second.HasAuthorityComponent ? TRUE : FALSE
                    );
                    registration->put_TreatAsSecure(schemeOptions->second.TreatAsSecure ? TRUE : FALSE);
                    if (!schemeOptions->second.AllowedOrigins.empty()) {
                        std::vector<std::wstring> allowedOrigins;
                        std::vector<LPCWSTR> allowedOriginPointers;
                        allowedOrigins.reserve(schemeOptions->second.AllowedOrigins.size());
                        allowedOriginPointers.reserve(schemeOptions->second.AllowedOrigins.size());
                        for (const std::string& allowedOrigin : schemeOptions->second.AllowedOrigins)
                            allowedOrigins.emplace_back(Utf8ToWide(allowedOrigin.c_str()));
                        for (const std::wstring& allowedOrigin : allowedOrigins)
                            allowedOriginPointers.push_back(allowedOrigin.c_str());
                        registration->SetAllowedOrigins(
                            static_cast<UINT32>(allowedOriginPointers.size()),
                            allowedOriginPointers.data()
                        );
                    }
                }
                registrations.emplace_back(registration);
            }

            if (!registrations.empty()) {
                std::vector<ICoreWebView2CustomSchemeRegistration*> rawRegistrations;
                rawRegistrations.reserve(registrations.size());
                for (auto& registration : registrations)
                    rawRegistrations.emplace_back(registration.get());

                options4->SetCustomSchemeRegistrations(
                    static_cast<UINT32>(rawRegistrations.size()), rawRegistrations.data()
                    );
            }
        }
    }

    if (requiresCustomSchemeRegistration && !appSchemeRegistrationSupported) {
        MessageBox(
            m_impl->_hWnd,
            L"This app requires WebView2 custom scheme registration options. Please update "
            L"WebView2 Runtime to a version that supports ICoreWebView2EnvironmentOptions4.",
            L"WebView2 Runtime Too Old", MB_OK | MB_ICONERROR
            );
        return false;
    }

    return true;
}

// Installs request interception used to serve responses for registered custom schemes.
// This handler must work across multiple WebView2 runtime versions.
void InfiniFrameWindow::AttachCustomSchemeHandler() {
    EventRegistrationToken webResourceRequestedToken;

    // Prefer the newer API when available so we can include request source kinds.
    // Fall back to the older filter API for compatibility with older runtimes.
    auto webview23 = m_impl->_webviewWindow.try_query<ICoreWebView2_23>();
    if (webview23) {
        // Intercept all URL patterns/contexts/source kinds. The custom-scheme dispatch
        // decision is made inside the callback after inspecting the request URI.
        webview23->AddWebResourceRequestedFilterWithRequestSourceKinds(
            L"*", COREWEBVIEW2_WEB_RESOURCE_CONTEXT_ALL,
            COREWEBVIEW2_WEB_RESOURCE_REQUEST_SOURCE_KINDS_ALL
            );
    } else {
        // Compatibility path for runtimes that do not expose ICoreWebView2_23.
        m_impl->_webviewWindow->AddWebResourceRequestedFilter(
            L"*", COREWEBVIEW2_WEB_RESOURCE_CONTEXT_ALL
            );
    }

    // Central interception callback: validates/normalizes custom-scheme requests and
    // attaches a synthetic response when the request targets an application-owned scheme.
    m_impl->_webviewWindow->add_WebResourceRequested(
        Callback<ICoreWebView2WebResourceRequestedEventHandler>(
            [this](ICoreWebView2*, ICoreWebView2WebResourceRequestedEventArgs* args) {
                if (m_impl->_isClosingOrClosed.load(std::memory_order_acquire))
                    return S_OK;

                try {
                wil::com_ptr<ICoreWebView2WebResourceRequest> req;
                if (FAILED(args->get_Request(&req)) || !req)
                    return S_OK;

                wil::unique_cotaskmem_string uri;
                req->get_Uri(&uri);
                std::wstring uriString = uri.get();
                wil::com_ptr<ICoreWebView2HttpRequestHeaders> requestHeaderCollection;
                std::wstring requestOrigin;
                if (SUCCEEDED(req->get_Headers(&requestHeaderCollection)) && requestHeaderCollection) {
                    wil::unique_cotaskmem_string originHeaderValue;
                    if (SUCCEEDED(requestHeaderCollection->GetHeader(L"Origin", &originHeaderValue)) &&
                        originHeaderValue.get() != nullptr &&
                        originHeaderValue.get()[0] != L'\0') {
                        requestOrigin = originHeaderValue.get();
                    }
                }

                if (uriString.find(L"/_framework/blazor.modules.json") != std::wstring::npos) {
                    static constexpr BYTE emptyModuleArray[] = {'[', ']'};
                    wil::com_ptr<IStream> dataStream;
                    dataStream.attach(
                        SHCreateMemStream(emptyModuleArray, sizeof(emptyModuleArray))
                        );
                    if (!dataStream)
                        return S_OK;

                    auto responseHeaders = infiniframe::BuildCustomSchemeResponseHeaders<wchar_t>(
                        std::wstring(L"application/json"), uriString, requestOrigin
                        );

                    wil::com_ptr<ICoreWebView2WebResourceResponse> response;
                    m_impl->_webviewEnvironment->CreateWebResourceResponse(
                        dataStream.get(), 200, L"OK", responseHeaders.c_str(), &response
                        );
                    args->put_Response(response.get());
                    return S_OK;
                }
                size_t colonPos = uriString.find(L':', 0);
                if (colonPos > 0) {
                    std::wstring scheme = uriString.substr(0, colonPos);
                    auto it = std::find(
                        m_impl->common._customSchemeNames.begin(), m_impl->common._customSchemeNames.end(),
                        scheme
                        );

                    if (it != m_impl->common._customSchemeNames.end() &&
                        m_impl->common._customSchemeCallback != nullptr) {
                        wil::unique_cotaskmem_string method;
                        if (FAILED(req->get_Method(&method)) || method.get() == nullptr)
                            return S_OK;

                        std::vector<std::pair<std::string, std::string>> copiedHeaders;
                        wil::com_ptr<ICoreWebView2HttpRequestHeaders> allHeaders;
                        wil::com_ptr<ICoreWebView2HttpHeadersCollectionIterator> headerIterator;
                        bool tooManyHeaders = false;
                        std::size_t totalHeaderBytes = 0;
                        if (SUCCEEDED(req->get_Headers(&allHeaders)) && allHeaders
                            && SUCCEEDED(allHeaders->GetIterator(&headerIterator)) && headerIterator) {
                            BOOL hasHeader = FALSE;
                            if (SUCCEEDED(headerIterator->get_HasCurrentHeader(&hasHeader))) {
                                while (hasHeader) {
                                    if (copiedHeaders.size() >= CustomSchemeRequest::MaxHeaderCount) {
                                        tooManyHeaders = true;
                                        break;
                                    }
                                    wil::unique_cotaskmem_string name;
                                    wil::unique_cotaskmem_string value;
                                    if (FAILED(headerIterator->GetCurrentHeader(&name, &value))
                                        || name.get() == nullptr || value.get() == nullptr)
                                        break;
                                    std::string headerName = WideToUtf8(name.get());
                                    std::string headerValue = WideToUtf8(value.get());
                                    totalHeaderBytes += headerName.size() + headerValue.size();
                                    if (totalHeaderBytes > CustomSchemeRequest::MaxHeaderBytes) {
                                        tooManyHeaders = true;
                                        break;
                                    }
                                    copiedHeaders.emplace_back(std::move(headerName), std::move(headerValue));
                                    if (FAILED(headerIterator->MoveNext(&hasHeader)))
                                        break;
                                }
                            }
                        }
                        if (tooManyHeaders) {
                            wil::com_ptr<IStream> emptyBody;
                            emptyBody.attach(SHCreateMemStream(nullptr, 0));
                            wil::com_ptr<ICoreWebView2WebResourceResponse> oversizedResponse;
                            if (emptyBody && SUCCEEDED(m_impl->_webviewEnvironment->CreateWebResourceResponse(
                                    emptyBody.get(), 431, L"Request Header Fields Too Large",
                                    L"Content-Type: text/plain; charset=utf-8\r\n", &oversizedResponse))
                                && oversizedResponse)
                                args->put_Response(oversizedResponse.get());
                            return S_OK;
                        }

                        std::vector<CustomSchemeHeader> requestHeaders;
                        requestHeaders.reserve(copiedHeaders.size());
                        for (const auto& [name, value] : copiedHeaders)
                            requestHeaders.push_back({name.c_str(), value.c_str()});

                        wil::com_ptr<IStream> requestContent;
                        uint64_t requestBodyLength = 0;
                        if (SUCCEEDED(req->get_Content(&requestContent)) && requestContent) {
                            STATSTG bodyStatistics{};
                            requestBodyLength = SUCCEEDED(requestContent->Stat(&bodyStatistics, STATFLAG_NONAME))
                                ? bodyStatistics.cbSize.QuadPart
                                : CustomSchemeRequest::UnknownBodyLength;
                        }

                        CustomSchemeResponse managedResponse{};
                        auto uriUtf8 = WideToUtf8(uriString.c_str());
                        auto methodUtf8 = WideToUtf8(method.get());
                        CustomSchemeRequest request{
                            .StructSize = sizeof(CustomSchemeRequest),
                            .AbiVersion = CustomSchemeRequest::CurrentAbiVersion,
                            .UriUtf8 = uriUtf8.c_str(),
                            .MethodUtf8 = methodUtf8.c_str(),
                            .Headers = requestHeaders.empty() ? nullptr : requestHeaders.data(),
                            .HeaderCount = static_cast<uint32_t>(requestHeaders.size()),
                            .Body = nullptr,
                            .BodyLength = requestBodyLength,
                            .ReadBody = requestContent ? ReadWebView2RequestBody : nullptr,
                            .BodyContext = requestContent.get()
                        };
                        const int handled = m_impl->common._customSchemeCallback(
                            &request, &managedResponse
                        );
                        infiniframe::CustomSchemeResponseLease responseLease(managedResponse);
                        if (handled == 0 || !infiniframe::IsValidCustomSchemeResponse(managedResponse))
                            return S_OK;

                        std::wstring contentTypeWS = Utf8ToWide(managedResponse.ContentTypeUtf8);
                        std::wstring reasonPhraseWS = Utf8ToWide(managedResponse.ReasonPhraseUtf8);
                        std::wstring additionalHeadersWS = Utf8ToWide(managedResponse.HeadersUtf8);
                        if (contentTypeWS.empty() || reasonPhraseWS.empty())
                            return S_OK;

                        wil::com_ptr<IStream> dataStream;
                        if (managedResponse.BodyKind == static_cast<uint32_t>(CustomSchemeBodyKind::Stream)) {
                            auto* stream = new (std::nothrow) ManagedCustomSchemeResponseStream(managedResponse);
                            if (stream == nullptr)
                                return S_OK;
                            dataStream.attach(stream);
                            responseLease.TransferOwnership();
                        }
                        else {
                            dataStream.attach(
                                SHCreateMemStream(
                                    reinterpret_cast<const BYTE*>(managedResponse.Body),
                                    static_cast<UINT>(managedResponse.ContentLength)
                                ));
                        }
                        if (!dataStream)
                            return S_OK;

                        wil::com_ptr<ICoreWebView2WebResourceResponse> response;
                        auto responseHeaders = infiniframe::BuildCustomSchemeResponseHeaders<wchar_t>(
                            contentTypeWS, uriString, requestOrigin, additionalHeadersWS, false
                            );
                        if (SUCCEEDED(
                            m_impl->_webviewEnvironment->CreateWebResourceResponse(
                                dataStream.get(), static_cast<int>(managedResponse.StatusCode), reasonPhraseWS.c_str(),
                                responseHeaders.c_str(), &response
                                )) && response) {
                            args->put_Response(response.get());
                        }
                    }
                }

                return S_OK;
                }
                catch (const std::exception& ex) {
                    OutputDebugStringA(ex.what());
                    return E_FAIL;
                }
                catch (...) {
                    OutputDebugStringA("Unhandled exception in custom scheme request callback.");
                    return E_FAIL;
                }
            }
            ).Get(),
        &webResourceRequestedToken
        );

    // Persist registration state so the handler can be removed during teardown.
    m_impl->_webResourceRequestedTokenForCustomScheme = webResourceRequestedToken;
    m_impl->_hasWebResourceRequestedToken = true;
}

void InfiniFrameWindow::AddCustomSchemeName(const char* scheme) {
    if (scheme == nullptr)
        return;
    if (m_impl->common._customSchemeNames.size() >= InfiniFrameWindowInitParams::MaxCustomSchemeNames)
        return;
    std::wstring wide = ToUTF16String(scheme);
    for (const auto& existing : m_impl->common._customSchemeNames) {
        if (_wcsicmp(existing.c_str(), wide.c_str()) == 0)
            return;
    }
    m_impl->common._customSchemeNames.emplace_back(std::move(wide));
}
