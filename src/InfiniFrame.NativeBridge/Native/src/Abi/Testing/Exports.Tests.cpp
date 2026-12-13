// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#include "Runtime/Internal/Interop/Types/InfiniFrameWindowInitParams.h"
#include "Runtime/Internal/Interop/Types/InfiniFrameApplicationInitParams.h"
#include "Abi/Exports.h"
#include "Runtime/Internal/WebView/CustomSchemeResponse.h"
#ifdef _WIN32
#include "Runtime/Platform/Windows/DarkMode.h"
#endif
#ifdef __APPLE__
#include "Runtime/Platform/Mac/Window.Cocoa.Internal.h"
#endif
#ifdef __linux__
#include "Runtime/Platform/Linux/Core/UiThread.Gtk.h"
#endif
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
#if defined(INFINIFRAME_BUILD_TEST_EXPORTS)

extern "C" {


#ifdef __APPLE__
EXPORTED InteropStatus InfiniFrameNativeTests_MacPooledHostCount(size_t* value) {
    return RunExportStatus(
        [&] {
            if (!EnsureOutNotNull(value, "value"))
                return;
            *value = PooledMacHostCountForTesting();
        });
}
#endif
EXPORTED InteropStatus InfiniFrameNativeTests_NativeParametersReturnAsIs(
    const InfiniFrameWindowInitParams* params,
    InfiniFrameWindowInitParams** new_params
    ) {
    if (new_params != nullptr) {
        *new_params = nullptr;
    }

    return RunExportStatus(
        [&] {
            if (!EnsureNotNull(params, "params") ||
                !EnsureNotNull(new_params, "new_params", ::InteropStatus::OutParameterSetToInvalidNull)) {
                return;
            }

            *new_params = new InfiniFrameWindowInitParams();

            // Content strings
            (*new_params)->StartString = DuplicateString(params->StartString);
            (*new_params)->StartUrl = DuplicateString(params->StartUrl);

            // Window identity strings
            (*new_params)->Title = DuplicateString(params->Title);
            (*new_params)->WindowIconFile = DuplicateString(params->WindowIconFile);
            (*new_params)->TemporaryFilesPath = DuplicateString(params->TemporaryFilesPath);
            (*new_params)->UserAgent = DuplicateString(params->UserAgent);
            (*new_params)->BrowserControlInitParameters = DuplicateString(params->BrowserControlInitParameters);
            (*new_params)->DefaultNotificationIcon = DuplicateString(params->DefaultNotificationIcon);

            // Runtime configuration
            (*new_params)->RemoteDebuggingPort = params->RemoteDebuggingPort;

            // Parent window
            (*new_params)->ParentInstance = params->ParentInstance;
            (*new_params)->ApplicationInstance = params->ApplicationInstance;

            // Event callbacks
            (*new_params)->ClosingHandler = params->ClosingHandler;
            (*new_params)->ClosedHandler = params->ClosedHandler;
            (*new_params)->FocusInHandler = params->FocusInHandler;
            (*new_params)->FocusOutHandler = params->FocusOutHandler;
            (*new_params)->ResizedHandler = params->ResizedHandler;
            (*new_params)->MaximizedHandler = params->MaximizedHandler;
            (*new_params)->RestoredHandler = params->RestoredHandler;
            (*new_params)->MinimizedHandler = params->MinimizedHandler;
            (*new_params)->MovedHandler = params->MovedHandler;
            (*new_params)->WebMessageReceivedHandler = params->WebMessageReceivedHandler;
            (*new_params)->WebMessageBytesReceivedHandler = params->WebMessageBytesReceivedHandler;
            (*new_params)->DebugEventHandler = params->DebugEventHandler;

            // Custom scheme support
            for (size_t i = 0; i < InfiniFrameWindowInitParams::MaxCustomSchemeNames; ++i) {
                (*new_params)->CustomSchemeNames[i] = params->CustomSchemeNames[i] != nullptr
                    ? DuplicateString(params->CustomSchemeNames[i])
                    : nullptr;
            }
            (*new_params)->CustomSchemeRegistrationOptionsJson =
                DuplicateString(params->CustomSchemeRegistrationOptionsJson);
            (*new_params)->CustomSchemeHandler = params->CustomSchemeHandler;
            (*new_params)->NavigationStartingHandler = params->NavigationStartingHandler;

            // Drag-and-drop
            (*new_params)->DragDropHandler = params->DragDropHandler;
            (*new_params)->DragDropEnabled = params->DragDropEnabled;

            // Window geometry
            (*new_params)->Left = params->Left;
            (*new_params)->Top = params->Top;
            (*new_params)->Width = params->Width;
            (*new_params)->Height = params->Height;
            (*new_params)->Zoom = params->Zoom;
            (*new_params)->MinWidth = params->MinWidth;
            (*new_params)->MinHeight = params->MinHeight;
            (*new_params)->MaxWidth = params->MaxWidth;
            (*new_params)->MaxHeight = params->MaxHeight;

            // Behavior flags
            (*new_params)->CenterOnInitialize = params->CenterOnInitialize;
            (*new_params)->Chromeless = params->Chromeless;
            (*new_params)->Transparent = params->Transparent;
            (*new_params)->ContextMenuEnabled = params->ContextMenuEnabled;
            (*new_params)->ZoomEnabled = params->ZoomEnabled;
            (*new_params)->DevToolsEnabled = params->DevToolsEnabled;
            (*new_params)->WebInspectorEnabled = params->WebInspectorEnabled;
            (*new_params)->FullScreen = params->FullScreen;
            (*new_params)->Maximized = params->Maximized;
            (*new_params)->Minimized = params->Minimized;
            (*new_params)->Resizable = params->Resizable;
            (*new_params)->Topmost = params->Topmost;
            (*new_params)->UseOsDefaultLocation = params->UseOsDefaultLocation;
            (*new_params)->UseOsDefaultSize = params->UseOsDefaultSize;
            (*new_params)->GrantBrowserPermissions = params->GrantBrowserPermissions;
            (*new_params)->MediaAutoplayEnabled = params->MediaAutoplayEnabled;
            (*new_params)->FileSystemAccessEnabled = params->FileSystemAccessEnabled;
            (*new_params)->WebSecurityEnabled = params->WebSecurityEnabled;
            (*new_params)->JavascriptClipboardAccessEnabled = params->JavascriptClipboardAccessEnabled;
            (*new_params)->MediaStreamEnabled = params->MediaStreamEnabled;
            (*new_params)->SmoothScrollingEnabled = params->SmoothScrollingEnabled;
            (*new_params)->IgnoreCertificateErrorsEnabled = params->IgnoreCertificateErrorsEnabled;
            (*new_params)->StatusBarEnabled = params->StatusBarEnabled;
            (*new_params)->BrowserShortcutsEnabled = params->BrowserShortcutsEnabled;
            (*new_params)->NotificationsEnabled = params->NotificationsEnabled;

            // Background color
            (*new_params)->BackgroundColorR = params->BackgroundColorR;
            (*new_params)->BackgroundColorG = params->BackgroundColorG;
            (*new_params)->BackgroundColorB = params->BackgroundColorB;
            (*new_params)->BackgroundColorA = params->BackgroundColorA;

            // Menu
            (*new_params)->MenuBarJson = DuplicateString(params->MenuBarJson);

            // ABI version
            (*new_params)->StructSize = params->StructSize;
        });
}

EXPORTED InteropStatus InfiniFrameNativeTests_FreeInitParams(InfiniFrameWindowInitParams* params) {
    return RunExportStatus(
        [&] {
            if (!EnsureNotNull(params, "params")) {
                return;
            }

            // Free all heap-allocated const char* fields
            delete[] params->StartString;
            delete[] params->StartUrl;
            delete[] params->Title;
            delete[] params->WindowIconFile;
            delete[] params->TemporaryFilesPath;
            delete[] params->UserAgent;
            delete[] params->BrowserControlInitParameters;
            delete[] params->DefaultNotificationIcon;
            for (size_t i = 0; i < InfiniFrameWindowInitParams::MaxCustomSchemeNames; ++i) {
                delete[] params->CustomSchemeNames[i];
            }
            delete[] params->CustomSchemeRegistrationOptionsJson;
            delete[] params->MenuBarJson;

            delete params;
        });
}

EXPORTED InteropStatus InfiniFrameNativeTests_NativeApplicationParametersReturnAsIs(
    const InfiniFrameApplicationInitParams* params,
    InfiniFrameApplicationInitParams** new_params
    ) {
    if (new_params != nullptr)
        *new_params = nullptr;

    return RunExportStatus(
        [&] {
            if (!EnsureNotNull(params, "params") ||
                !EnsureNotNull(new_params, "new_params", ::InteropStatus::OutParameterSetToInvalidNull)) {
                return;
            }

            *new_params = new InfiniFrameApplicationInitParams{
                DuplicateString(params->WebView2RuntimePath),
                DuplicateString(params->NotificationRegistrationId),
                DuplicateString(params->AppUserModelId),
                DuplicateString(params->DefaultNotificationIcon),
                params->StructSize
            };
        });
}

EXPORTED InteropStatus InfiniFrameNativeTests_FreeApplicationParameters(InfiniFrameApplicationInitParams* params) {
    return RunExportStatus(
        [&] {
            if (!EnsureNotNull(params, "params"))
                return;
            delete[] params->WebView2RuntimePath;
            delete[] params->NotificationRegistrationId;
            delete[] params->AppUserModelId;
            delete[] params->DefaultNotificationIcon;
            delete params;
        });
}

EXPORTED InteropStatus InfiniFrameNativeTests_ConsumeCustomSchemeResponse(
    void* callbackPointer,
    uint64_t* contentLength,
    uint32_t* byteSum,
    int* valid
    ) {
    if (contentLength != nullptr)
        *contentLength = 0;
    if (byteSum != nullptr)
        *byteSum = 0;
    if (valid != nullptr)
        *valid = 0;

    return RunExportStatus(
        [&] {
            if (!EnsureNotNull(callbackPointer, "callbackPointer") ||
                !EnsureNotNull(contentLength, "contentLength", ::InteropStatus::OutParameterSetToInvalidNull) ||
                !EnsureNotNull(byteSum, "byteSum", ::InteropStatus::OutParameterSetToInvalidNull) ||
                !EnsureNotNull(valid, "valid", ::InteropStatus::OutParameterSetToInvalidNull)) {
                return;
            }

            auto callback = reinterpret_cast<WebResourceRequestedCallback>(callbackPointer);
            CustomSchemeResponse response{};
            char testUrl[] = "test://platform-abi";
            CustomSchemeRequest request{
                .StructSize = sizeof(CustomSchemeRequest),
                .AbiVersion = CustomSchemeRequest::CurrentAbiVersion,
                .UriUtf8 = testUrl,
                .MethodUtf8 = "GET",
                .Headers = nullptr,
                .HeaderCount = 0,
                .Body = nullptr,
                .BodyLength = 0,
                .ReadBody = nullptr,
                .BodyContext = nullptr
            };
            const int handled = callback(&request, &response);
            infiniframe::CustomSchemeResponseLease responseLease(response);
            if (handled == 0 || !infiniframe::IsValidBufferedCustomSchemeResponse(response))
                return;

            uint32_t sum = 0;
            for (uint64_t i = 0; i < response.ContentLength; ++i)
                sum += response.Body[i];
            *contentLength = response.ContentLength;
            *byteSum = sum;
            *valid = 1;
        });
}

#ifdef __linux__
EXPORTED InteropStatus InfiniFrameNativeTests_GtkUiThreadLifecycle(int* result) {
    if (result != nullptr) {
        *result = 0;
    }

    return RunExportStatus(
        [&] {
            if (!EnsureNotNull(result, "result", ::InteropStatus::OutParameterSetToInvalidNull)) {
                return;
            }

            // Exercise repeated init/shutdown cycles to verify:
            //  - unique_ptr<thread> is properly reset (no leak / no use-after-free)
            //  - std::atexit is registered at most once
            //  - re-initialization after shutdown succeeds
            for (int i = 0; i < 2; ++i) {
                infiniframe::linux_gtk::ui_thread::EnsureInitialized();
                infiniframe::linux_gtk::ui_thread::Shutdown();
            }

            // Final init so the process can exit cleanly through the atexit path.
            infiniframe::linux_gtk::ui_thread::EnsureInitialized();
            infiniframe::linux_gtk::ui_thread::RequestShutdown();

            *result = 1;
        });
}
#endif

#ifdef _WIN32
EXPORTED InteropStatus InfiniFrameNativeTests_IsColorSchemeChange(const LPARAM lParam, int* result) {
    if (result != nullptr) {
        *result = 0;
    }

    return RunExportStatus(
        [&] {
            if (!EnsureNotNull(result, "result", ::InteropStatus::OutParameterSetToInvalidNull)) {
                return;
            }

            *result = IsColorSchemeChange(lParam) ? 1 : 0;
        });
}
#endif
}

#endif
