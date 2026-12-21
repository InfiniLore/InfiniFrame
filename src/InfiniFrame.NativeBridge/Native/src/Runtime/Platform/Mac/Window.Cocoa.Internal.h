#pragma once
// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#include <atomic>
#include <chrono>
#include <condition_variable>
#include <mutex>
#include <unordered_map>
#include <vector>
#include <string>

#include <Cocoa/Cocoa.h>
#import <WebKit/WKWebView.h>
#import <WebKit/WKWebViewConfiguration.h>
#import <WebKit/WKUserContentController.h>

#include "Runtime/Internal/Interop/Types/InfiniFrameWindow.h"
#include "Runtime/Internal/Window/CommonWindowState.h"

@
class UiDelegate;
@
class NavigationDelegate;
@
class WindowDelegate;
@
class UrlSchemeHandler;

// A pooled host owns every AppKit/WebKit object whose destruction can race WebKit's display
// link.  It is deliberately separate from an InfiniFrameWindow logical session.
struct PooledMacHost {
    std::string compatibilityKey;
    bool reusable = true;
    bool waitingForFullScreenTransition = false;
    bool waitingForDeminiaturization = false;
    id reusabilityObserver = nil;
    NSWindow* window = nil;
    WKWebView* webview = nil;
    WKWebViewConfiguration* webviewConfiguration = nil;
    UiDelegate* uiDelegate = nil;
    NavigationDelegate* navigationDelegate = nil;
    WindowDelegate* windowDelegate = nil;
    std::vector<UrlSchemeHandler*> urlSchemeHandlers;
};

// Process-shutdown hook; must run on AppKit's main thread.
void DrainPooledMacHosts();
size_t PooledMacHostCountForTesting();
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
struct InfiniFrameWindow::Impl {
    CommonWindowState common;
    NSWindow* _window = nil;
    WKWebView* _webview = nil;
    WKWebViewConfiguration* _webviewConfiguration = nil;
    UiDelegate* _uiDelegate = nil;
    NavigationDelegate* _navigationDelegate = nil;
    WindowDelegate* _windowDelegate = nil;
    NSWindow* _nativeParentWindow = nil;
    id _parentWillCloseObserver = nil;
    std::vector<UrlSchemeHandler*> _urlSchemeHandlers;

    std::string _temporaryFilesPath;

    bool _chromeless = false;
    bool _webviewReady = false;
    bool _startupVisibilityShown = false;
    bool _startupMinimized = false;
    bool _startupMaximized = false;
    bool _focusAfterDeminiaturize = false;
    bool _requestedFullScreen = false;
    bool _fullScreenTransitionInProgress = false;
    bool _fullScreenTransitionRequestedByApi = false;
    std::chrono::steady_clock::time_point _fullScreenTransitionStartedAt;
    bool _isClosingOrClosed = false;
    bool _nativeDestructionScheduled = false;
    bool _applicationNotifiedClosed = false;
    std::string _hostCompatibilityKey;
    std::atomic<bool> _windowClosed = false;
    std::mutex _windowClosedMutex;
    std::condition_variable _windowClosedCondition;

    // Messages queued while WKWebView is still loading (e.g. sent from WindowCreated handler).
    // Flushed on the first didFinishNavigation callback.
    std::vector<std::string> _pendingWebMessages;
    std::vector<std::vector<uint8_t>> _pendingWebByteMessages;
    std::size_t _pendingWebByteMessageBytes = 0;

    int _zoom = 100;
    CGFloat _preMaximizedWidth = 0;
    CGFloat _preMaximizedHeight = 0;
    CGFloat _preMaximizedXPosition = 0;
    CGFloat _preMaximizedYPosition = 0;

    // Menu bar state
    NSMenu* _menuBar = nil;
    NSString* _menuBarJson = nil;
    std::unordered_map<std::string, NSInteger> _menuItemIdToTag;
    std::unordered_map<NSInteger, std::string> _menuTagToItemId;
    NSInteger _nextMenuTag = 1;
    id _menuActionHandler = nil;

    std::vector<Monitor> GetMonitors() const;
    void SetUserAgent(const char* userAgent);
    void SetPreference(NSString* key, NSNumber* value);
    void SetPreference(NSString* key, NSString* value);
    void AddCustomScheme(const char* scheme, WebResourceRequestedCallback requestHandler);
    bool LeasePooledMacHost(const std::string& compatibilityKey);
    void ReturnPooledMacHost(bool reusable = true, bool transitionInProgress = false);
};
