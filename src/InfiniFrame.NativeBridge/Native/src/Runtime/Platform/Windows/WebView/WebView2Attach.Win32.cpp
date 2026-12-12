// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#include <WebView2EnvironmentOptions.h>
#include <comdef.h>

#include <chrono>
#include <cwchar>
#include <filesystem>
#include <format>
#include <fstream>
#include <stdexcept>
#include <vector>

#include "Embedded/Embedded.h"
#include "Runtime/Platform/Windows/Window.Win32.Context.h"
#include "Runtime/Platform/Windows/WebView/WebView2ByteTransport.Win32.h"
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
using namespace Microsoft::WRL;

namespace {
    int64_t unix_timestamp_milliseconds_utc() {
        return std::chrono::duration_cast<std::chrono::milliseconds>(
                std::chrono::system_clock::now().time_since_epoch()
                )
            .count();
    }

}

void InfiniFrameWindow::Show(const bool isAlreadyShown) {
    // Show the native host immediately.  The HWND paints the configured
    // background while WebView2 initializes, and keeping it mapped is
    // important: WebView2 can finish navigation and accept automation input
    // while a hidden parent still has no visible compositor surface.
    if (!isAlreadyShown)
        ShowWindow(m_impl->_hWnd, SW_SHOWNOACTIVATE);

    UpdateWindow(m_impl->_hWnd);
    if (!m_impl->_webviewController) {
        if (!m_impl->common._webView2RuntimePath.empty() || EnsureWebViewIsInstalled())
            AttachWebView();
        else
            throw std::runtime_error("WebView2 Runtime is not installed and automatic installation failed.");
    }
}

void InfiniFrameWindow::ShowAfterInitialNavigation() {
    if (m_impl->_startupVisibilityShown || m_impl->_isClosingOrClosed.load(std::memory_order_acquire) ||
        m_impl->_hWnd == nullptr)
        return;
    m_impl->_startupVisibilityShown = true;
    ShowWindow(m_impl->_hWnd, SW_SHOWNOACTIVATE);
    RefitContent();
    InvalidateRect(m_impl->_hWnd, nullptr, TRUE);
    UpdateWindow(m_impl->_hWnd);
    if (m_impl->_startupMinimized)
        ShowWindow(m_impl->_hWnd, SW_MINIMIZE);
    else if (m_impl->_startupMaximized)
        ShowWindow(m_impl->_hWnd, SW_MAXIMIZE);
}

// Initializes and attaches the WebView2 instance to this window.
//
// Responsibility:
// - Perform one-shot WebView2 initialization for this native window instance.
// - Create environment/controller, apply settings, and wire all required callbacks.
// - Leave the object in a consistent state when initialization fails or is aborted.
//
// High-level flow:
// 1) Bail out if the window is closing/closed, or if initialization already started/completed.
// 2) Resolve the optional runtime path configured for this window.
// 3) Build browser startup arguments from feature flags/host parameters.
// 4) Create WebView2 environment and controller asynchronously.
// 5) Configure WebView and subscribe event handlers (navigation, messaging, permissions, etc.).
// 6) Finalize initialized flags on success; clear initializing flag on all exit paths.
//
// Notes for maintainers:
// - This function is intentionally stateful and order-sensitive; guard checks must remain first.
// - `_isWebView2Initializing` prevents duplicate concurrent initialization.
// - Async callbacks depend on stable captured values; do not convert locked snapshots to borrowed refs.
void InfiniFrameWindow::AttachWebView() {
    // Guard: no attachment work should run after close has been requested.
    if (m_impl->_isClosingOrClosed.load(std::memory_order_acquire))
        return;

    // Guard: avoid concurrent or repeated initialization.
    if (m_impl->_isWebView2Initializing || m_impl->_isInitialized)
        return;
    m_impl->_isWebView2Initializing = true;

    // Keep a local owned value alive until environment creation has consumed it.
    const std::wstring configuredRuntimePath = m_impl->common._webView2RuntimePath;
    PCWSTR runtimePath = configuredRuntimePath.empty() ? nullptr : configuredRuntimePath.c_str();

    // Compose WebView2 command-line switches from current window/browser options.
    // This string is passed to environment creation and controls browser process behavior.
    std::wstring startupString;
    if (!m_impl->common._userAgent.empty())
        startupString += L"--user-agent=\"" + m_impl->common._userAgent + L"\" ";
    if (m_impl->common._mediaAutoplayEnabled)
        startupString += L"--autoplay-policy=no-user-gesture-required ";
    if (m_impl->common._fileSystemAccessEnabled)
        startupString += L"--allow-file-access-from-files ";
    if (!m_impl->common._webSecurityEnabled)
        startupString += L"--disable-web-security ";
    if (m_impl->common._javascriptClipboardAccessEnabled)
        startupString += L"--enable-javascript-clipboard-access ";
    if (m_impl->common._mediaStreamEnabled)
        startupString += L"--enable-usermedia-screen-capturing ";
    if (!m_impl->common._smoothScrollingEnabled)
        startupString += L"--disable-smooth-scrolling ";
    if (m_impl->common._ignoreCertificateErrorsEnabled)
        startupString += L"--ignore-certificate-errors ";
    if (!m_impl->common._browserControlInitParameters.empty())
        startupString += m_impl->common._browserControlInitParameters; //e.g.--hide-scrollbars
    if (m_impl->common._remoteDebuggingPort > 0) {
        startupString += std::format(
            L" --remote-debugging-address=127.0.0.1 --remote-debugging-port={}",
            m_impl->common._remoteDebuggingPort);
    }

    auto options = Microsoft::WRL::Make<CoreWebView2EnvironmentOptions>();
    if (startupString.length() > 0)
        options->put_AdditionalBrowserArguments(startupString.c_str());

    if (!RegisterCustomSchemesOnOptions(options.Get())) {
        m_impl->_isWebView2Initializing = false;
        return;
    }

    PCWSTR userDataPath = nullptr;
    if (!m_impl->_temporaryFilesPath.empty()) {
        if (EnsureDirectoryWritable(m_impl->_temporaryFilesPath))
            userDataPath = m_impl->_temporaryFilesPath.c_str();
        else
            TraceTeardown(
                L"AttachWebView: temporary user-data path is not writable. Falling back to default path. path=%ls",
                m_impl->_temporaryFilesPath.c_str()
                );
    }

    HRESULT envResult = CreateCoreWebView2EnvironmentWithOptions(
        runtimePath, userDataPath, options.Get(),
        Callback<ICoreWebView2CreateCoreWebView2EnvironmentCompletedHandler>(
            [this](const HRESULT result, ICoreWebView2Environment* env) -> HRESULT {
                if (m_impl->_isClosingOrClosed.load(std::memory_order_acquire)) {
                    m_impl->_isWebView2Initializing = false;
                    TraceTeardown(L"CreateEnvironment callback while closing; finalizing close");
                    PostMessage(m_impl->_hWnd, WM_CLOSE, 0, 0);
                    return S_OK;
                }
                if (result != S_OK) {
                    m_impl->_isWebView2Initializing = false;
                    ShowAfterInitialNavigation();
                    TraceTeardown(L"CreateEnvironment callback failed hr=0x%08X", static_cast<unsigned>(result));
                    return result;
                }
                if (env == nullptr) {
                    m_impl->_isWebView2Initializing = false;
                    ShowAfterInitialNavigation();
                    return E_POINTER;
                }
                // The asynchronous controller operation owns its environment until completion.
                // Do not publish it to m_impl yet: CloseWebView may run while WebView2 is inside
                // this callback, and releasing the environment re-entrantly can crash the runtime.
                wil::com_ptr<ICoreWebView2Environment> environment;
                HRESULT envResult = env->QueryInterface(&environment);
                if (envResult != S_OK) {
                    m_impl->_isWebView2Initializing = false;
                    return envResult;
                }

                const HRESULT createControllerHr = environment->CreateCoreWebView2Controller(
                    m_impl->_hWnd,
                    Callback<ICoreWebView2CreateCoreWebView2ControllerCompletedHandler>(
                        [this, environment](const HRESULT result, ICoreWebView2Controller* controller) -> HRESULT {
                            if (m_impl->_isClosingOrClosed.load(std::memory_order_acquire)) {
                                // Keep the late controller alive until after this WebView2 callback
                                // unwinds. The posted WM_CLOSE performs normal controller and HWND
                                // teardown outside EmbeddedBrowserWebView's completion stack.
                                m_impl->_webviewEnvironment = environment;
                                if (controller != nullptr)
                                    controller->QueryInterface(&m_impl->_webviewController);
                                m_impl->_isWebView2Initializing = false;
                                TraceTeardown(L"CreateController callback while closing; finalizing close");
                                PostMessage(m_impl->_hWnd, WM_CLOSE, 0, 0);
                                return S_OK;
                            }
                            if (result != S_OK) {
                                m_impl->_isWebView2Initializing = false;
                                ShowAfterInitialNavigation();
                                TraceTeardown(
                                    L"CreateController callback failed hr=0x%08X", static_cast<unsigned>(result)
                                    );
                                return result;
                            }
                            if (controller == nullptr) {
                                m_impl->_isWebView2Initializing = false;
                                ShowAfterInitialNavigation();
                                return E_POINTER;
                            }

                            m_impl->_webviewEnvironment = environment;
                            HRESULT envResult = controller->QueryInterface(&m_impl->_webviewController);
                            if (envResult != S_OK) {
                                m_impl->_isWebView2Initializing = false;
                                ShowAfterInitialNavigation();
                                return envResult;
                            }
                            m_impl->_webviewController->get_CoreWebView2(&m_impl->_webviewWindow);
                            if (!m_impl->_webviewWindow) {
                                m_impl->_isWebView2Initializing = false;
                                return E_FAIL;
                            }

                            const auto js_wide = Embedded::InfiniFrameJsUtf16();
                            OutputDebugStringW(
                                std::format(L"[InfiniFrame] Bridge script length: {} chars\n", js_wide.size()).c_str()
                                );

                            struct NavigateOnce {
                                InfiniFrameWindow* self;
                                bool fired = false;

                                void navigate() {
                                    if (fired)
                                        return;
                                    fired = true;
                                    if (!self->m_impl->common._startUrl.empty())
                                        self->m_impl->_webviewWindow->Navigate(self->m_impl->common._startUrl.c_str());
                                    else if (!self->m_impl->common._startString.empty())
                                        self->m_impl->_webviewWindow->NavigateToString(
                                            self->m_impl->common._startString.c_str()
                                            );
                                    else {
                                        OutputDebugStringW(
                                            L"[InfiniFrame] ERROR: Neither StartUrl nor StartString was specified\n"
                                            );
                                        self->m_impl->_isWebView2Initializing = false;
                                        self->ShowAfterInitialNavigation();
                                    }
                                }
                            };
                            auto nav = std::make_shared<NavigateOnce>(NavigateOnce{this});

                            HRESULT settingsResult = ApplyInitialWebViewSettings();
                            if (FAILED(settingsResult)) {
                                m_impl->_isWebView2Initializing = false;
                                ShowAfterInitialNavigation();
                                SignalReadyFailure();
                                return settingsResult;
                            }

                            EventRegistrationToken webMessageToken;
                            m_impl->_webviewWindow->add_WebMessageReceived(
                                Callback<ICoreWebView2WebMessageReceivedEventHandler>(
                                    [this](ICoreWebView2*, ICoreWebView2WebMessageReceivedEventArgs* args) -> HRESULT {
                                        if (m_impl->_isClosingOrClosed.load(std::memory_order_acquire))
                                            return S_OK;

                                        wil::unique_cotaskmem_string message;
                                        wil::unique_cotaskmem_string source;
                                        HRESULT messageStatus = args->TryGetWebMessageAsString(&message);
                                        args->get_Source(&source);
                                        if ((source.get() == nullptr || source.get()[0] == L'\0')
                                            && m_impl->_webviewWindow != nullptr)
                                            m_impl->_webviewWindow->get_Source(&source);

                                        auto discardTransfer = [&](auto iterator) {
                                            const std::filesystem::path path = iterator->second.Path;
                                            m_impl->_outstandingByteBufferBytes -= iterator->second.Size;
                                            iterator->second.Handle.reset();
                                            m_impl->_byteFileTransfers.erase(iterator);
                                            infiniframe::windows::byte_transport::DeleteTemporaryFile(path);
                                        };
                                        auto postByteAck = [&](
                                                               std::wstring_view transferId,
                                                               bool success,
                                                               std::wstring_view reason = L""
                                                           ) {
                                            std::wstring response(infiniframe::windows::byte_transport::AckPrefix);
                                            response += transferId;
                                            response += success ? L":ok" : L":error";
                                            if (!success && !reason.empty()) {
                                                response += L":";
                                                response += reason;
                                            }
                                            m_impl->_webviewWindow->PostWebMessageAsString(response.c_str());
                                        };

                                        const auto now = std::chrono::steady_clock::now();
                                        for (auto transfer = m_impl->_byteFileTransfers.begin();
                                             transfer != m_impl->_byteFileTransfers.end();) {
                                            if (now - transfer->second.LastUpdated
                                                <= infiniframe::windows::byte_transport::TransferLifetime) {
                                                ++transfer;
                                                continue;
                                            }
                                            discardTransfer(transfer++);
                                        }

                                        if (SUCCEEDED(messageStatus) && message) {
                                            const std::wstring_view controlMessage(message.get());
                                            std::wstring transferId;
                                            if (infiniframe::windows::byte_transport::ParseControlId(
                                                    controlMessage,
                                                    infiniframe::windows::byte_transport::ReleasePrefix,
                                                    transferId
                                                )) {
                                                auto pending = m_impl->_byteFileTransfers.find(transferId);
                                                if (pending != m_impl->_byteFileTransfers.end()
                                                    && pending->second.Direction
                                                        == InfiniFrameWindow::Impl::ByteTransferDirection::ToPage
                                                    && source
                                                    && pending->second.Source == source.get())
                                                    discardTransfer(pending);
                                                return S_OK;
                                            }

                                            if (infiniframe::windows::byte_transport::ParseControlId(
                                                    controlMessage,
                                                    infiniframe::windows::byte_transport::FailedPrefix,
                                                    transferId
                                                )) {
                                                auto pending = m_impl->_byteFileTransfers.find(transferId);
                                                if (pending != m_impl->_byteFileTransfers.end()
                                                    && pending->second.Direction
                                                        == InfiniFrameWindow::Impl::ByteTransferDirection::FromPage
                                                    && source
                                                    && pending->second.Source == source.get()) {
                                                    discardTransfer(pending);
                                                    postByteAck(transferId, false, L"page-file-write-failed");
                                                }
                                                return S_OK;
                                            }

                                            if (infiniframe::windows::byte_transport::ParseControlId(
                                                    controlMessage,
                                                    infiniframe::windows::byte_transport::CompletePrefix,
                                                    transferId
                                                )) {
                                                auto pending = m_impl->_byteFileTransfers.find(transferId);
                                                if (pending == m_impl->_byteFileTransfers.end()
                                                    || pending->second.Direction
                                                        != InfiniFrameWindow::Impl::ByteTransferDirection::FromPage
                                                    || !source
                                                    || pending->second.Source != source.get())
                                                    return S_OK;

                                                std::vector<uint8_t> bytes;
                                                const bool readSuccess =
                                                    infiniframe::windows::byte_transport::ReadFile(
                                                        pending->second.Path,
                                                        static_cast<std::size_t>(pending->second.Size),
                                                        bytes
                                                    );
                                                if (readSuccess
                                                    && m_impl->common._webMessageBytesReceivedCallback != nullptr) {
                                                    auto sourceUtf8 = WideToUtf8(source.get());
                                                    m_impl->common._webMessageBytesReceivedCallback(
                                                        bytes.data(),
                                                        bytes.size(),
                                                        sourceUtf8.c_str()
                                                    );
                                                }
                                                discardTransfer(pending);
                                                postByteAck(transferId, readSuccess, L"native-file-read-failed");
                                                return S_OK;
                                            }

                                            std::wstring transferIdFromPage;
                                            std::size_t byteLength = 0;
                                            if (infiniframe::windows::byte_transport::ParsePageByteRequest(
                                                    controlMessage,
                                                    transferIdFromPage,
                                                    byteLength
                                                )) {
                                                auto rejectByteRequest = [&](std::wstring_view reason) {
                                                    postByteAck(transferIdFromPage, false, reason);
                                                };
                                                if (!source
                                                    || m_impl->_byteFileTransfers.contains(transferIdFromPage)
                                                    || m_impl->_byteFileTransfers.size()
                                                        >= infiniframe::windows::byte_transport::MaximumConcurrentTransfers
                                                    || m_impl->_outstandingByteBufferBytes + byteLength
                                                        > infiniframe::windows::byte_transport::MaximumMessageBytes) {
                                                    rejectByteRequest(L"request-capacity-or-id");
                                                    return S_OK;
                                                }

                                                wil::com_ptr<ICoreWebView2Environment14> environment14;
                                                wil::com_ptr<ICoreWebView2_23> webview23;
                                                if (!m_impl->_webviewEnvironment
                                                    || FAILED(m_impl->_webviewEnvironment->QueryInterface(
                                                        IID_PPV_ARGS(&environment14)))
                                                    || FAILED(m_impl->_webviewWindow->QueryInterface(
                                                        IID_PPV_ARGS(&webview23))))
                                                {
                                                    rejectByteRequest(L"filesystem-api-unavailable");
                                                    return S_OK;
                                                }

                                                std::filesystem::path filePath;
                                                try {
                                                    filePath = infiniframe::windows::byte_transport::CreateTemporaryFilePath();
                                                } catch (...) {
                                                    rejectByteRequest(L"temporary-file-create-failed");
                                                    return S_OK;
                                                }
                                                if (!infiniframe::windows::byte_transport::ResizeFile(filePath, byteLength)) {
                                                    infiniframe::windows::byte_transport::DeleteTemporaryFile(filePath);
                                                    rejectByteRequest(L"temporary-file-resize-failed");
                                                    return S_OK;
                                                }

                                                wil::com_ptr<ICoreWebView2FileSystemHandle> fileHandle;
                                                wil::com_ptr<ICoreWebView2ObjectCollection> additionalObjects;
                                                if (!infiniframe::windows::byte_transport::CreateFileHandleCollection(
                                                        environment14.get(),
                                                        filePath,
                                                        COREWEBVIEW2_FILE_SYSTEM_HANDLE_PERMISSION_READ_WRITE,
                                                        fileHandle,
                                                        additionalObjects
                                                    )) {
                                                    infiniframe::windows::byte_transport::DeleteTemporaryFile(filePath);
                                                    rejectByteRequest(L"filesystem-handle-create-failed");
                                                    return S_OK;
                                                }
                                                wil::unique_cotaskmem_string currentSource;
                                                if (FAILED(m_impl->_webviewWindow->get_Source(&currentSource))
                                                    || !currentSource
                                                    || std::wstring_view(currentSource.get()) != source.get()) {
                                                    infiniframe::windows::byte_transport::DeleteTemporaryFile(filePath);
                                                    rejectByteRequest(L"source-changed");
                                                    return S_OK;
                                                }
                                                const std::wstring response =
                                                    L"{\"__infiniframeNativeBytes\":true,\"direction\":\"fromPage\",\"transferId\":\""
                                                    + transferIdFromPage + L"\",\"length\":" + std::to_wstring(byteLength) + L"}";
                                                m_impl->_byteFileTransfers.emplace(
                                                    transferIdFromPage,
                                                    InfiniFrameWindow::Impl::ByteFileTransfer {
                                                        fileHandle,
                                                        filePath,
                                                        byteLength,
                                                        source.get(),
                                                        InfiniFrameWindow::Impl::ByteTransferDirection::FromPage,
                                                        std::chrono::steady_clock::now()
                                                    }
                                                );
                                                m_impl->_outstandingByteBufferBytes += byteLength;
                                                if (FAILED(webview23->PostWebMessageAsJsonWithAdditionalObjects(
                                                        response.c_str(),
                                                        additionalObjects.get()
                                                    ))) {
                                                    auto pending = m_impl->_byteFileTransfers.find(transferIdFromPage);
                                                    if (pending != m_impl->_byteFileTransfers.end())
                                                        discardTransfer(pending);
                                                    rejectByteRequest(L"object-post-failed");
                                                }
                                                return S_OK;
                                            }
                                        }
                                        if (FAILED(messageStatus)) {
                                            OutputDebugStringW(
                                                L"[InfiniFrame/Windows] WebView2 rejected or could not read a web message "
                                                L"as a string. Use window.infiniframe.host.postData() with a serialized envelope.\n");
                                            return S_OK;
                                        }
                                        if ((source.get() == nullptr || source.get()[0] == L'\0') &&
                                            m_impl->_webviewWindow != nullptr) {
                                            m_impl->_webviewWindow->get_Source(&source);
                                        }

                                        // Guard: skip empty/null messages to avoid invoking managed delegate with invalid data
                                        if (message.get() != nullptr && message.get()[0] != L'\0') {
                                            auto msgUtf8 = WideToUtf8(message.get());
                                            auto srcUtf8 = WideToUtf8(source.get());
                                            m_impl->common._webMessageReceivedCallback(
                                                msgUtf8.c_str(), srcUtf8.c_str());
                                        }
                                        return S_OK;
                                    }
                                    ).Get(),
                                &webMessageToken
                                );
                            m_impl->_webMessageReceivedToken = webMessageToken;
                            m_impl->_hasWebMessageReceivedToken = true;

                            AttachCustomSchemeHandler();

                            EventRegistrationToken permissionRequestedToken;
                            m_impl->_webviewWindow->add_PermissionRequested(
                                Callback<ICoreWebView2PermissionRequestedEventHandler>(
                                    [this](ICoreWebView2*, ICoreWebView2PermissionRequestedEventArgs* args) -> HRESULT {
                                        if (m_impl->_isClosingOrClosed.load(std::memory_order_acquire))
                                            return S_OK;

#ifdef COREWEBVIEW2_PERMISSION_KIND_AUTOPLAY
                                        COREWEBVIEW2_PERMISSION_KIND permissionKind =
                                            COREWEBVIEW2_PERMISSION_KIND_UNKNOWN_PERMISSION;
                                        if (args != nullptr)
                                            args->get_PermissionKind(&permissionKind);
                                        if (permissionKind == COREWEBVIEW2_PERMISSION_KIND_AUTOPLAY) {
                                            args->put_State(
                                                m_impl->common._mediaAutoplayEnabled
                                                ? COREWEBVIEW2_PERMISSION_STATE_ALLOW
                                                : COREWEBVIEW2_PERMISSION_STATE_DENY
                                                );
                                            return S_OK;
                                        }
#endif

                                        if (m_impl->common._grantBrowserPermissions)
                                            args->put_State(COREWEBVIEW2_PERMISSION_STATE_ALLOW);
                                        return S_OK;
                                    }
                                    ).Get(),
                                &permissionRequestedToken
                                );
                            m_impl->_permissionRequestedToken = permissionRequestedToken;
                            m_impl->_hasPermissionRequestedToken = true;

                            EventRegistrationToken navigationStartingToken;
                            m_impl->_webviewWindow->add_NavigationStarting(
                                Callback<ICoreWebView2NavigationStartingEventHandler>(
                                    [this](ICoreWebView2*, ICoreWebView2NavigationStartingEventArgs* args) -> HRESULT {
                                        if (m_impl->_isClosingOrClosed.load(std::memory_order_acquire) || args ==
                                            nullptr)
                                            return S_OK;

                                        UINT64 navigationId = 0;
                                        args->get_NavigationId(&navigationId);
                                        BindNavigationBackendId(navigationId);

                                        if (m_impl->common._navigationStartingCallback == nullptr)
                                            return S_OK;

                                        wil::unique_cotaskmem_string uri;
                                        args->get_Uri(&uri);
                                        BOOL isUserInitiated = FALSE;
                                        args->get_IsUserInitiated(&isUserInitiated);
                                        BOOL isRedirected = FALSE;
                                        args->get_IsRedirected(&isRedirected);

                                        // WebView2 NavigationStartingEventArgs does not expose IsMainFrame.
                                        // Default to TRUE (main frame) for the managed callback.
                                        int isMainFrame = 1;

                                        auto uriUtf8 = WideToUtf8(uri.get());
                                        int cancel = m_impl->common._navigationStartingCallback(
                                            uriUtf8.c_str(), isUserInitiated ? 1 : 0, isRedirected ? 1 : 0, isMainFrame
                                            );
                                        if (cancel) {
                                            args->put_Cancel(TRUE);
                                        }
                                        return S_OK;
                                    }
                                    ).Get(),
                                &navigationStartingToken
                                );
                            m_impl->_navigationStartingToken = navigationStartingToken;
                            m_impl->_hasNavigationStartingToken = true;

                            // Subscribe to NavigationCompleted so that any messages queued
                            // before WebView2 was ready (e.g. from a WindowCreated handler)
                            // are flushed once the first page navigation finishes and the
                            // InfiniFrame bridge script is guaranteed to be running.
                            EventRegistrationToken navigationCompletedToken;
                            m_impl->_webviewWindow->add_NavigationCompleted(
                                Callback<ICoreWebView2NavigationCompletedEventHandler>(
                                    [this](ICoreWebView2*, ICoreWebView2NavigationCompletedEventArgs* args) -> HRESULT {
                                        if (m_impl->_isClosingOrClosed.load(std::memory_order_acquire))
                                            return S_OK;

                                        BOOL isSuccess = TRUE;
                                        COREWEBVIEW2_WEB_ERROR_STATUS webErrorStatus =
                                            COREWEBVIEW2_WEB_ERROR_STATUS_UNKNOWN;
                                        UINT64 navigationId = 0;
                                        if (args != nullptr) {
                                            args->get_IsSuccess(&isSuccess);
                                            args->get_WebErrorStatus(&webErrorStatus);
                                            args->get_NavigationId(&navigationId);
                                        }

                                        wil::unique_cotaskmem_string source;
                                        if (m_impl->_webviewWindow != nullptr)
                                            m_impl->_webviewWindow->get_Source(&source);

                                        if (isSuccess) {
                                            auto sourceUtf8 = WideToUtf8(source.get());
                                            InvokeDebugEvent(
                                                "Navigation",
                                                "Navigation completed",
                                                "Info",
                                                sourceUtf8.c_str(),
                                                0,
                                                unix_timestamp_milliseconds_utc(),
                                                nullptr
                                                );
                                        } else {
                                            const std::wstring payload = std::format(
                                                L"{{\"webErrorStatus\":{}}}",
                                                static_cast<int>(webErrorStatus)
                                                );
                                            auto sourceUtf8 = WideToUtf8(source.get());
                                            auto payloadUtf8 = WideToUtf8(payload.c_str());
                                            InvokeDebugEvent(
                                                "Navigation",
                                                "Navigation failed",
                                                "Error",
                                                sourceUtf8.c_str(),
                                                static_cast<int>(webErrorStatus),
                                                unix_timestamp_milliseconds_utc(),
                                                payloadUtf8.c_str()
                                                );
                                            InvokeDebugEvent(
                                                "ScriptError",
                                                "Navigation failed",
                                                "Error",
                                                sourceUtf8.c_str(),
                                                static_cast<int>(webErrorStatus),
                                                unix_timestamp_milliseconds_utc(),
                                                payloadUtf8.c_str()
                                                );
                                        }

                                        if (!m_impl->_pendingWebMessages.empty() && m_impl->_webviewWindow) {
                                            for (const auto& msg : m_impl->_pendingWebMessages) {
                                                HRESULT postStatus = m_impl->_webviewWindow->PostWebMessageAsString(msg.c_str());
                                                if (FAILED(postStatus))
                                                    OutputDebugStringW(
                                                        L"[InfiniFrame/Windows] WebView2 rejected an outbound web message.\n");
                                            }
                                            m_impl->_pendingWebMessages.clear();
                                        }
                                        ShowAfterInitialNavigation();
                                        CompleteNavigationAndSignalReady(
                                            navigationId, isSuccess != FALSE, static_cast<int>(webErrorStatus),
                                            isSuccess ? nullptr : "WebView2 navigation failed."
                                            );
                                        return S_OK;
                                    }
                                    ).Get(),
                                &navigationCompletedToken
                                );
                            m_impl->_navigationCompletedToken = navigationCompletedToken;
                            m_impl->_hasNavigationCompletedToken = true;

                            if (auto webview2_2 = m_impl->_webviewWindow.try_query<ICoreWebView2_2>()) {
                                EventRegistrationToken processFailedToken;
                                webview2_2->add_ProcessFailed(
                                    Callback<ICoreWebView2ProcessFailedEventHandler>(
                                        [this](ICoreWebView2*, ICoreWebView2ProcessFailedEventArgs* args) -> HRESULT {
                                            if (m_impl->_isClosingOrClosed.load(std::memory_order_acquire))
                                                return S_OK;

                                            COREWEBVIEW2_PROCESS_FAILED_KIND processFailedKind =
                                                COREWEBVIEW2_PROCESS_FAILED_KIND_BROWSER_PROCESS_EXITED;
                                            if (args != nullptr)
                                                args->get_ProcessFailedKind(&processFailedKind);

                                            const std::wstring payload = std::format(
                                                L"{{\"processFailedKind\":{}}}",
                                                static_cast<int>(processFailedKind)
                                                );
                                            auto payloadUtf8 = WideToUtf8(payload.c_str());
                                            InvokeDebugEvent(
                                                "Process",
                                                "WebView2 process failed",
                                                "Error",
                                                nullptr,
                                                static_cast<int>(processFailedKind),
                                                unix_timestamp_milliseconds_utc(),
                                                payloadUtf8.c_str()
                                                );
                                            return S_OK;
                                        }
                                        ).Get(),
                                    &processFailedToken
                                    );
                                m_impl->_processFailedToken = processFailedToken;
                                m_impl->_hasProcessFailedToken = true;
                            }

                            HRESULT addScriptHr = m_impl->_webviewWindow->AddScriptToExecuteOnDocumentCreated(
                                js_wide.c_str(),
                                Callback<ICoreWebView2AddScriptToExecuteOnDocumentCreatedCompletedHandler>(
                                    [nav, this](const HRESULT errorCode, LPCWSTR id) -> HRESULT {
                                        OutputDebugStringW(
                                            std::format(
                                                L"[InfiniFrame] AddScriptToExecuteOnDocumentCreated callback: "
                                                L"hr=0x{:08X} id={}\n",
                                                static_cast<unsigned>(errorCode), id ? id : L"(null)"
                                                )
                                            .c_str()
                                            );
                                        if (m_impl->_isClosingOrClosed.load(std::memory_order_acquire))
                                            return S_OK;
                                        nav->navigate();
                                        return S_OK;
                                    }
                                    ).Get()
                                );

                            if (FAILED(addScriptHr))
                                nav->navigate();

                            RefitContent();
                            FocusWebView2();

                            if (m_impl->_topmost)
                                SetTopmost(true);

                            m_impl->_isInitialized = true;
                            m_impl->_isWebView2Initializing = false;
                            return S_OK;
                        }
                        ).Get()
                    );
                if (FAILED(createControllerHr)) {
                    m_impl->_isWebView2Initializing = false;
                    ShowAfterInitialNavigation();
                }

                return createControllerHr;
            }
            ).Get()
        );

    if (envResult != S_OK) {
        m_impl->_isWebView2Initializing = false;
        ShowAfterInitialNavigation();
        _com_error err(envResult);
        LPCTSTR errMsg = err.ErrorMessage();
        MessageBox(m_impl->_hWnd, errMsg, L"Error instantiating webview", MB_OK);
    }
}
