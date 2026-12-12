#pragma once
// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#include <atomic>
#include <chrono>
#include <cstdint>
#include <unordered_map>
#include <filesystem>
#include <string>
#include <unordered_map>
#include <vector>

#include <windows.h>
#include <wil/com.h>
#include <WebView2.h>

#include "Runtime/Internal/Interop/Types/InfiniFrameWindow.h"
#include "Runtime/Internal/Window/CommonWindowState.h"
#include "Runtime/Platform/Windows/ToastHandler.h"
#include "Runtime/Internal/Utilities/Dimensions.h"
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------

struct InfiniFrameWindow::Impl {
    enum class ByteTransferDirection {
        ToPage,
        FromPage
    };

    struct ByteFileTransfer {
        wil::com_ptr<ICoreWebView2FileSystemHandle> Handle;
        std::filesystem::path Path;
        std::uint64_t Size = 0;
        std::wstring Source;
        ByteTransferDirection Direction = ByteTransferDirection::ToPage;
        std::chrono::steady_clock::time_point LastUpdated = std::chrono::steady_clock::now();
    };

    CommonWindowState common;
    std::wstring _temporaryFilesPath;
    std::wstring _notificationRegistrationId;
    std::wstring _windowsAppUserModelId;

    bool _notificationsEnabled = false;
    std::string _platformDefaultNotificationIcon;
    bool _isInitialized = false;
    bool _isWebView2Initializing = false;
    bool _startupVisibilityShown = false;
    bool _startupMinimized = false;
    bool _startupMaximized = false;
    std::atomic<bool> _isClosingOrClosed = false;
    bool _centerOnInitialize = false;
    bool _chromeless = false;
    bool _fullScreen = false;
    bool _maximized = false;
    bool _minimized = false;
    bool _resizable = true;
    bool _topmost = false;
    bool _useOsDefaultLocation = false;
    bool _useOsDefaultSize = false;
    bool _hasSavedRect = false;

    RECT _savedRect = {};

    int _lastLeft = INT_MIN;
    int _lastTop = INT_MIN;
    int _lastWidth = INT_MIN;
    int _lastHeight = INT_MIN;

    int _zoom = 100;
    int _minWidth = MinWindowDimension;
    int _minHeight = MinWindowDimension;
    int _maxWidth = MaxWindowDimension;
    int _maxHeight = MaxWindowDimension;

    HWND _hWnd = nullptr;
    HWND _pendingOwnerHwnd = nullptr;
    bool _ownerAssigned = false;
    wil::com_ptr<ICoreWebView2Controller> _webviewController;
    wil::com_ptr<ICoreWebView2> _webviewWindow;
    wil::com_ptr<ICoreWebView2Environment> _webviewEnvironment;

    EventRegistrationToken _webMessageReceivedToken = {};
    EventRegistrationToken _webResourceRequestedTokenForCustomScheme = {};
    EventRegistrationToken _permissionRequestedToken = {};
    EventRegistrationToken _navigationCompletedToken = {};
    EventRegistrationToken _navigationStartingToken = {};
    EventRegistrationToken _processFailedToken = {};
    bool _hasWebMessageReceivedToken = false;
    bool _hasWebResourceRequestedToken = false;
    bool _hasPermissionRequestedToken = false;
    bool _hasNavigationCompletedToken = false;
    bool _hasNavigationStartingToken = false;
    bool _hasProcessFailedToken = false;

    // Messages queued while WebView2 is still initializing (e.g. sent from WindowCreated).
    // Flushed to the WebView on the first NavigationCompleted event.
    std::vector<std::wstring> _pendingWebMessages;
    std::unordered_map<std::wstring, ByteFileTransfer> _byteFileTransfers;
    std::uint64_t _outstandingByteBufferBytes = 0;
    std::uint64_t _nextByteBufferId = 0;

    std::unique_ptr<WinToastHandler> _toastHandler;

    // ── Native menu bar ──────────────────────────────────────────────────
    HMENU _menuBar = nullptr;
    std::string _menuBarJson;
    std::unordered_map<std::string, UINT> _menuItemIdToCommandId;
    std::unordered_map<UINT, std::string> _menuCommandIdToItemId;
    UINT _nextMenuCommandId = 1;
};

struct InfiniFrameWindowAccess {
    static InfiniFrameWindow::Impl* Get(InfiniFrameWindow& window) noexcept {
        return window.m_impl.get();
    }
};
