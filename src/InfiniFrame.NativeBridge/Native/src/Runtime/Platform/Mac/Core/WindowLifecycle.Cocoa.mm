// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#include <stdexcept>

#include "../Window.Cocoa.Internal.h"
#include "Runtime/Internal/Application/InfiniFrameApplication.h"
#include "../MacDiagnostics.h"
#include "../Delegates/UrlSchemeHandler.h"
#include "../Delegates/UiDelegate.h"
#include "../Delegates/NavigationDelegate.h"
#include "../Delegates/WindowDelegate.h"
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// Safely runs a block on the main GCD queue.
/// If already on the main thread, runs synchronously; otherwise dispatches synchronously.
static void DispatchToMainSync(void (^block)()) {
    if ([NSThread isMainThread]) {
        block();
    } else {
        dispatch_sync(dispatch_get_main_queue(), block);
    }
}

void InfiniFrameWindow::Center()
{
    [m_impl->_window center];
    [m_impl->_window makeKeyAndOrderFront: m_impl->_window];
}

void InfiniFrameWindow::ClearBrowserAutoFill()
{
    // TODO
}

void InfiniFrameWindow::Close()
{
    infiniframe::macos::LogLifecycle("window-close-request", this);
    DispatchToMainSync(^{
        if (this->m_impl->_isClosingOrClosed || this->m_impl->_window == nil) return;
        infiniframe::macos::NativeCallbackScope callbackScope;
        if (this->InvokeClose()) return;
        this->CloseWebView();
    });
}

void InfiniFrameWindow::WaitForExit()
{
    infiniframe::macos::LogLifecycle("window-wait-begin", this);
    // Do not call [NSApp run] here. Test hosts and embedding applications can already
    // own the main CFRunLoop; starting a nested application run loop may terminate the
    // process when the last test window closes. Pump only until this window closes.
    if (![NSThread isMainThread]) {
        std::unique_lock lock(m_impl->_windowClosedMutex);
        m_impl->_windowClosedCondition.wait(lock, [this] {
            return m_impl->_windowClosed.load(std::memory_order_acquire);
        });
        infiniframe::macos::LogLifecycle("window-wait-complete", this);
        return;
    }

    while (!m_impl->_windowClosed.load(std::memory_order_acquire)) {
        @autoreleasepool {
            [[NSRunLoop mainRunLoop] runMode:NSDefaultRunLoopMode
                                   beforeDate:[NSDate dateWithTimeIntervalSinceNow:0.05]];
        }
    }
    infiniframe::macos::LogLifecycle("window-wait-complete", this);
}

void InfiniFrameWindow::CloseWebView()
{
    infiniframe::macos::LogLifecycle("window-native-closed", this);
    if (m_impl->_isClosingOrClosed)
        return;
    m_impl->_isClosingOrClosed = true;
    m_impl->_webviewReady = false;
    m_impl->_pendingWebMessages.clear();
    m_impl->_pendingWebByteMessages.clear();
    m_impl->_pendingWebByteMessageBytes = 0;

    if (m_impl->_webviewConfiguration != nil) {
        [m_impl->_webviewConfiguration.userContentController removeScriptMessageHandlerForName:@"infiniFrameInterop"];
        [m_impl->_webviewConfiguration.userContentController removeAllUserScripts];
    }

    for (UrlSchemeHandler* handler : m_impl->_urlSchemeHandlers)
        [handler invalidate];

    if (m_impl->_webview != nil) {
        [m_impl->_webview stopLoading];
        m_impl->_webview.UIDelegate = nil;
        m_impl->_webview.navigationDelegate = nil;
        // Replace the old document before the host is leased again.  The shared process pool is
        // intentionally process-scoped; document JS and pending navigation are not.
        [m_impl->_webview loadHTMLString:@"" baseURL:nil];
    }
    if (m_impl->_uiDelegate != nil) {
        m_impl->_uiDelegate->infiniFrame = nullptr;
        m_impl->_uiDelegate->window = nil;
        m_impl->_uiDelegate->webMessageReceivedCallback = nullptr;
        m_impl->_uiDelegate->webMessageBytesReceivedCallback = nullptr;
    }
    if (m_impl->_navigationDelegate != nil) { m_impl->_navigationDelegate->infiniFrame = nullptr; m_impl->_navigationDelegate->window = nil; }
    if (m_impl->_windowDelegate != nil) m_impl->_windowDelegate->infiniFrame = nullptr;
    m_impl->_focusAfterDeminiaturize = false;
    if (m_impl->_parentWillCloseObserver != nil) {
        [[NSNotificationCenter defaultCenter] removeObserver:m_impl->_parentWillCloseObserver];
        m_impl->_parentWillCloseObserver = nil;
    }
    if (m_impl->_nativeParentWindow != nil) [m_impl->_nativeParentWindow removeChildWindow:m_impl->_window];
    m_impl->_nativeParentWindow = nil;
    FinishCloseWebView();
}

void InfiniFrameWindow::FinishCloseWebView()
{
    // A fullscreen window is not reusable even after its transition callback has fired:
    // AppKit still owns the window's fullscreen Space until it is explicitly exited.
    // Returning it as reusable lets the next logical session inherit stale fullscreen state.
    bool fullscreenNeedsQuarantine =
        m_impl->_fullScreenTransitionInProgress ||
        (([m_impl->_window styleMask] & NSWindowStyleMaskFullScreen) != 0);
    bool canReuseHost = ![m_impl->_window isMiniaturized] && !fullscreenNeedsQuarantine;
    if (m_impl->_windowDelegate != nil)
        m_impl->_windowDelegate->infiniFrame = nullptr;
    m_impl->_preMaximizedWidth = m_impl->_preMaximizedHeight = 0;
    m_impl->_preMaximizedXPosition = m_impl->_preMaximizedYPosition = 0;
    // Keep AppKit's standard zoom state from leaking into the next logical session
    // when this native window is returned to the pool.
    if (canReuseHost && [m_impl->_window isZoomed])
        [m_impl->_window zoom:nil];
    // AppKit's fullscreen and minimize transitions are asynchronous. Avoid mutating or
    // hiding the NSWindow while one is in flight; the pooled-host observer will restore
    // its normal level and order it out after AppKit delivers the matching notification.
    if (canReuseHost) {
        [m_impl->_window setLevel:NSNormalWindowLevel];
        [m_impl->_window orderOut:nil];
    }
    // Hosts use WKWebsiteDataStore.nonPersistentDataStore.  Do not make close depend on
    // removeDataOfTypes: its completion can be indefinitely delayed by WebKit while a view is
    // hidden, which would deadlock WaitForExit.  The old document, scripts, handlers, and all
    // native callback routes have already been synchronously detached above.
    m_impl->ReturnPooledMacHost(canReuseHost, m_impl->_fullScreenTransitionInProgress);
    CompleteCloseAfterWebKitTeardown();
}

void InfiniFrameWindow::CompleteCloseAfterWebKitTeardown()
{
    infiniframe::macos::LogLifecycle("window-webkit-teardown-complete", this);
    {
        infiniframe::macos::NativeCallbackScope callbackScope;
        InvokeClosed();
    }
    SignalWindowClosed();
    ScheduleTeardownCompletion();
    // Queue loop termination after the teardown milestone has been queued. This
    // lets the AppKit run loop drain WebKit callbacks before NSApplication.run()
    // returns to managed disposal.
    if (_application != nullptr && !m_impl->_applicationNotifiedClosed) {
        m_impl->_applicationNotifiedClosed = true;
        _application->NotifyWindowClosed(this);
    }

    // Defer one main-queue turn so SafeHandle disposal from a reverse P/Invoke callback never
    // deletes the C++ session while AppKit is unwinding through that callback.
    if (m_impl->_nativeDestructionScheduled) {
        dispatch_async(dispatch_get_main_queue(), ^{
            delete this;
        });
    }
}

void InfiniFrameWindow::ScheduleTeardownCompletion()
{
    CompleteOperationsForClose();
    CompleteNavigationForClose();
    CompleteDialogsForClose();
    CFRunLoopRef mainRunLoop = CFRunLoopGetMain();
    CFRunLoopPerformBlock(mainRunLoop, kCFRunLoopCommonModes, ^{
        SignalTeardown();
    });
    CFRunLoopWakeUp(mainRunLoop);
}

void InfiniFrameWindow::ScheduleDeferredDestruction()
{
    void (^requestDestruction)() = ^{
        if (this->m_impl->_nativeDestructionScheduled)
            return;

        infiniframe::macos::LogLifecycle("window-destruction-request", this);
        this->m_impl->_nativeDestructionScheduled = true;
        if (!this->m_impl->_isClosingOrClosed) {
            this->CloseWebView();
            this->PrepareForDeferredDestruction();
            // Completion queues our one deletion turn after the asynchronous store reset.
            return;
        }
        this->PrepareForDeferredDestruction();

        // Still defer one main-queue turn so disposal from
        // an AppKit delegate cannot delete the instance while that delegate is executing.
        dispatch_async(dispatch_get_main_queue(), ^{
            delete this;
        });
    };

    if ([NSThread isMainThread]) {
        requestDestruction();
        return;
    }

    // Do not dispatch_sync from a worker thread. WaitForExit can be pumping the default
    // AppKit run-loop mode, which does not necessarily service main-queue synchronous work.
    // The native instance is now self-owned, so it is safe for SafeHandle disposal to return
    // before this request reaches AppKit.
    dispatch_async(dispatch_get_main_queue(), requestDestruction);
}

void InfiniFrameWindow::SignalWindowClosed()
{
    m_impl->_windowClosed.store(true, std::memory_order_release);
    m_impl->_windowClosedCondition.notify_all();
}

void InfiniFrameWindow::PrepareForDeferredDestruction()
{
    m_impl->_isClosingOrClosed = true;
    m_impl->_webviewReady = false;
    m_impl->_pendingWebMessages.clear();
    m_impl->_pendingWebByteMessages.clear();
    m_impl->_pendingWebByteMessageBytes = 0;

    m_impl->common._closingCallback = nullptr;
    m_impl->common._closedCallback = nullptr;
    m_impl->common._focusInCallback = nullptr;
    m_impl->common._focusOutCallback = nullptr;
    m_impl->common._movedCallback = nullptr;
    m_impl->common._resizedCallback = nullptr;
    m_impl->common._maximizedCallback = nullptr;
    m_impl->common._restoredCallback = nullptr;
    m_impl->common._minimizedCallback = nullptr;
    m_impl->common._debugEventCallback = nullptr;
    m_impl->common._customSchemeCallback = nullptr;
    m_impl->common._webMessageReceivedCallback = nullptr;
    m_impl->common._webMessageBytesReceivedCallback = nullptr;

    if (m_impl->_uiDelegate != nil) {
        m_impl->_uiDelegate->webMessageReceivedCallback = nullptr;
        m_impl->_uiDelegate->webMessageBytesReceivedCallback = nullptr;
    }
    for (UrlSchemeHandler* handler : m_impl->_urlSchemeHandlers)
        [handler invalidate];
}
