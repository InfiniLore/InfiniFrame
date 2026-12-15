// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
#include "../Window.Cocoa.Internal.h"
#import <WebKit/WKContentWorld.h>

#include "../CocoaCoordinates.h"
#include "../WebKit/InfiniFrameWebView.h"

#include "Runtime/Internal/Utilities/StringCopy.h"
#include <stdexcept>
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
static const int MAX_WINDOW_DIMENSION = 10000;

static NSString* RequireUtf8String(const char* value, const char* argumentName)
{
    if (value == nullptr)
        throw std::invalid_argument(std::string(argumentName) + " is null.");
    NSString* result = [NSString stringWithUTF8String:value];
    if (result == nil)
        throw std::invalid_argument(std::string(argumentName) + " is not valid UTF-8.");
    return result;
}

void InfiniFrameWindow::ApplyMediaAutoplayConfiguration()
{
    if (m_impl == nullptr || m_impl->_webviewConfiguration == nil)
        return;

    SEL selector = NSSelectorFromString(@"setMediaTypesRequiringUserActionForPlayback:");
    if (![m_impl->_webviewConfiguration respondsToSelector: selector])
        return;

    using SetMediaTypesFn = void (*)(id, SEL, NSUInteger);
    auto setter = reinterpret_cast<SetMediaTypesFn>(
        [m_impl->_webviewConfiguration methodForSelector: selector]);

    const NSUInteger mediaTypesMask =
        m_impl->common._mediaAutoplayEnabled ? 0u : NSUIntegerMax;

    setter(m_impl->_webviewConfiguration, selector, mediaTypesMask);
}

void InfiniFrameWindow::GetTransparentEnabled(bool* enabled) const
{
    *enabled = m_impl->common._transparentEnabled;
}

void InfiniFrameWindow::GetContextMenuEnabled(bool* enabled) const
{
    // Returns cached state; actual context menu is controlled via InfiniFrameWebView override.
    *enabled = m_impl->common._contextMenuEnabled;
}

void InfiniFrameWindow::GetZoomEnabled(bool* enabled) const
{
    // Returns cached state; actual zoom is controlled via InfiniFrameWebView override.
    *enabled = m_impl->common._zoomEnabled;
}

void InfiniFrameWindow::GetStatusBarEnabled(bool* enabled) const
{
    // WKWebView has no native status bar — this flag is stored for API consistency.
    *enabled = m_impl->common._statusBarEnabled;
}

void InfiniFrameWindow::GetDevToolsEnabled(bool* enabled) const
{
    *enabled = m_impl->common._devToolsEnabled;
}

void InfiniFrameWindow::GetFullScreen(bool* fullScreen) const
{
    *fullScreen = ([m_impl->_window styleMask] & NSWindowStyleMaskFullScreen) != 0;
}

void InfiniFrameWindow::GetMaximized(bool* isMaximized) const
{
    bool isFullScreen = false;
    GetFullScreen(&isFullScreen);
    if (isFullScreen)
    {
        *isMaximized = false;
        return;
    }
    *isMaximized = m_impl->_preMaximizedWidth > 0 || [m_impl->_window isZoomed];
}

void InfiniFrameWindow::GetMinimized(bool* isMinimized) const
{
    *isMinimized = [m_impl->_window isMiniaturized];
}

void InfiniFrameWindow::GetPosition(int* x, int* y) const
{
    NSRect frame = [m_impl->_window frame];
    *x = static_cast<int>(roundf(frame.origin.x));
    *y = static_cast<int>(roundf(infiniframe::macos::GlobalDesktopTop() - NSMaxY(frame)));
}

void InfiniFrameWindow::GetResizable(bool* resizable) const
{
    *resizable = (([m_impl->_window styleMask] & NSWindowStyleMaskResizable) == NSWindowStyleMaskResizable);
}

void InfiniFrameWindow::GetFocused(bool* isFocused) const
{
    if (!isFocused)
        return;

    if (!m_impl->_window)
    {
        *isFocused = false;
        return;
    }

    *isFocused = [NSApp isActive] && [m_impl->_window isKeyWindow];
}

unsigned int InfiniFrameWindow::GetScreenDpi() const
{
    NSScreen* screen = [m_impl->_window screen];
    if (screen == nil)
        screen = [NSScreen mainScreen];
    CGFloat scale = screen != nil ? [screen backingScaleFactor] : 1.0;
    return static_cast<unsigned int>(roundf(static_cast<float>(96.0 * scale)));
}

void InfiniFrameWindow::GetSize(int* width, int* height) const
{
    NSSize size = [m_impl->_window frame].size;
    if (width) *width = static_cast<int>(roundf(size.width));
    if (height) *height = static_cast<int>(roundf(size.height));
}

void InfiniFrameWindow::GetMaxSize(int* width, int* height) const
{
    NSSize maxSize = [m_impl->_window maxSize];
    if (width) *width = static_cast<int>(roundf(maxSize.width));
    if (height) *height = static_cast<int>(roundf(maxSize.height));
}

void InfiniFrameWindow::GetMinSize(int* width, int* height) const
{
    NSSize minSize = [m_impl->_window minSize];
    if (width) *width = static_cast<int>(roundf(minSize.width));
    if (height) *height = static_cast<int>(roundf(minSize.height));
}

const char* InfiniFrameWindow::GetTitle() const
{
    return AllocateStringCopy(m_impl->common._windowTitle);
}

const char* InfiniFrameWindow::GetCurrentUrl() const
{
    if (m_impl->_webview == nil)
        return AllocateStringCopy(NativeString());
    NSString* url = m_impl->_webview.URL.absoluteString;
    return AllocateStringCopy(url ? std::string([url UTF8String]) : std::string());
}

void InfiniFrameWindow::GetTopmost(bool* topmost) const
{
    *topmost = [m_impl->_window level] == NSFloatingWindowLevel;
}

void InfiniFrameWindow::GetZoom(int* zoom) const
{
    CGFloat rawValue = [m_impl->_webview magnification];
    rawValue = (rawValue * 100.0) + 0.5;
    *zoom = static_cast<int>(rawValue);
}

void InfiniFrameWindow::NavigateToString(const char* content)
{
    if (m_impl->_isClosingOrClosed || m_impl->_webview == nil)
        return;

    WKNavigation* navigation = [m_impl->_webview loadHTMLString:RequireUtf8String(content, "content") baseURL:nil];
    if (navigation != nil)
        BindNavigationBackendId(reinterpret_cast<uint64_t>(navigation));
}

void InfiniFrameWindow::NavigateToUrl(const char* url)
{
    if (m_impl->_isClosingOrClosed || m_impl->_webview == nil)
        return;

    NSString* nsurlstring = RequireUtf8String(url, "url");
    NSURL *nsurl = [NSURL URLWithString: nsurlstring];
    if (nsurl == nil)
        throw std::invalid_argument("url is not a valid URL.");
    NSURLRequest *nsrequest = [NSURLRequest requestWithURL: nsurl];
    WKNavigation* navigation = [m_impl->_webview loadRequest: nsrequest];
    if (navigation != nil)
        BindNavigationBackendId(reinterpret_cast<uint64_t>(navigation));
}

void InfiniFrameWindow::Restore()
{
    bool minimized;
    bool maximized;
    GetMinimized(&minimized);
    GetMaximized(&maximized);
    if (minimized) SetMinimized(false);
    if (maximized) SetMaximized(false);
}

static std::string BuildMacWebMessageJs(const char* message) {
    @autoreleasepool {
        NSString* nsmessage = RequireUtf8String(message, "message");

        NSData* data = [
            NSJSONSerialization
            dataWithJSONObject: @[nsmessage]
            options: 0
            error: nil];

        NSString *nsmessageJson = [
            [[NSString alloc]
            initWithData: data
            encoding: NSUTF8StringEncoding] autorelease];

        nsmessageJson = [
            [nsmessageJson substringToIndex: ([nsmessageJson length] - 1)]
            substringFromIndex: 1
        ];

        NSString *javaScriptToEval = [NSString stringWithFormat: @"__infiniframe_dispatch(%@)", nsmessageJson];
        return std::string([javaScriptToEval UTF8String]);
    }
}

static void DispatchMacWebMessage(WKWebView* webView, const char* message) {
    @autoreleasepool {
        NSString* nsmessage = RequireUtf8String(message, "message");
        if (@available(macOS 11.0, *)) {
            NSDictionary<NSString*, id>* arguments = @{@"message": nsmessage};
            [webView callAsyncJavaScript:@"window.__infiniframe_dispatch(message);"
                               arguments:arguments
                                 inFrame:nil
                        inContentWorld:[WKContentWorld pageWorld]
                       completionHandler:^(id, NSError* error) {
                           if (error != nil)
                               NSLog(@"[InfiniFrame/macOS] WKWebView rejected an outbound web message: %@", error);
                       }];
            return;
        }

        // Keep support for the documented macOS 10.15 minimum, which predates argument-based JavaScript calls.
        std::string legacyScript = BuildMacWebMessageJs(message);
        NSString* nsScript = [NSString stringWithUTF8String:legacyScript.c_str()];
        [webView evaluateJavaScript:nsScript completionHandler:^(id, NSError* error) {
            if (error != nil)
                NSLog(@"[InfiniFrame/macOS] WKWebView rejected an outbound web message: %@", error);
        }];
    }
}

void InfiniFrameWindow::FlushPendingWebMessages() {
    m_impl->_webviewReady = true;
    if (!m_impl->_pendingWebMessages.empty()) {
        for (const auto& message : m_impl->_pendingWebMessages)
            DispatchMacWebMessage(m_impl->_webview, message.c_str());
        m_impl->_pendingWebMessages.clear();
    }
    if (!m_impl->_pendingWebByteMessages.empty()) {
        auto pending = std::move(m_impl->_pendingWebByteMessages);
        m_impl->_pendingWebByteMessages.clear();
        m_impl->_pendingWebByteMessageBytes = 0;
        for (const auto& bytes : pending)
            (void)SendWebMessageBytes(bytes.data(), bytes.size());
    }
}

void InfiniFrameWindow::SendWebMessage(const char* message)
{
    if (m_impl->_isClosingOrClosed || m_impl->_webview == nil)
        return;

    if (!m_impl->_webviewReady) {
        // WKWebView is still loading (e.g. message sent from WindowCreated handler).
        // Queue the payload; it will be passed as an argument after the first didFinishNavigation callback.
        if (message != nullptr) {
            (void)RequireUtf8String(message, "message");
            m_impl->_pendingWebMessages.emplace_back(message);
        }
        return;
    }

    DispatchMacWebMessage(m_impl->_webview, message);
}

InteropStatus InfiniFrameWindow::SendWebMessageBytes(const uint8_t* bytes, const std::size_t byteLength) {
    constexpr std::size_t MaximumWkNativeByteMessageBytes = 1024 * 1024;
    if (byteLength > 0 && bytes == nullptr)
        return InteropStatus::InvalidArgument;
    if (@available(macOS 11.0, *)) {
        // WKWebView callAsyncJavaScript can carry native Foundation arrays on this OS.
    } else {
        return InteropStatus::NotSupported;
    }
    if (m_impl->_isClosingOrClosed || m_impl->_webview == nil)
        return InteropStatus::OperationFailed;
    if (!m_impl->_webviewReady) {
        if (m_impl->_pendingWebByteMessages.size() >= 4
            || m_impl->_pendingWebByteMessageBytes + byteLength > 64ull * 1024ull * 1024ull)
            return InteropStatus::OperationFailed;
        std::vector<uint8_t> pending;
        if (byteLength > 0)
            pending.assign(bytes, bytes + byteLength);
        m_impl->_pendingWebByteMessages.push_back(std::move(pending));
        m_impl->_pendingWebByteMessageBytes += byteLength;
        return InteropStatus::Succeeded;
    }
    if (@available(macOS 11.0, *)) {
        if (byteLength > MaximumWkNativeByteMessageBytes)
            return InteropStatus::InvalidArgument;
        NSMutableArray<NSNumber*>* values = [NSMutableArray arrayWithCapacity:byteLength];
        for (std::size_t index = 0; index < byteLength; index++)
            [values addObject:@(bytes[index])];
        NSDictionary<NSString*, id>* arguments = @{ @"bytes": values };
        [m_impl->_webview callAsyncJavaScript:
            @"window.__infiniframe_dispatch_bytes(new Uint8Array(bytes));"
            arguments:arguments
            inFrame:nil
            inContentWorld:WKContentWorld.pageWorld
            completionHandler:^(id, NSError* error) {
                if (error != nil)
                    NSLog(@"[InfiniFrame/macOS] WKWebView rejected native byte message: %@", error);
            }];
        return InteropStatus::Succeeded;
    }
    return InteropStatus::NotSupported;
}

void InfiniFrameWindow::SetDevToolsEnabled(bool enabled)
{
    m_impl->common._devToolsEnabled = enabled;
    m_impl->SetPreference(@"developerExtrasEnabled", enabled ? @YES : @NO);
}

void InfiniFrameWindow::SetTransparentEnabled(bool enabled)
{
    m_impl->common._transparentEnabled = enabled;

    [m_impl->_window setOpaque:enabled ? NO : YES];
    [m_impl->_window setBackgroundColor:enabled ? [NSColor clearColor] : [NSColor windowBackgroundColor]];

    if (m_impl->_webview != nil) {
        [m_impl->_webview setUnderPageBackgroundColor:enabled ? [NSColor clearColor] : [NSColor whiteColor]];
    }
}

void InfiniFrameWindow::SetContextMenuEnabled(bool enabled)
{
    m_impl->common._contextMenuEnabled = enabled;
    if (m_impl->_webview != nil) {
        InfiniFrameWebView* webView = (InfiniFrameWebView*)m_impl->_webview;
        [webView setInfiniFrameContextMenuEnabled:enabled ? YES : NO];
    }
}

void InfiniFrameWindow::SetMediaAutoplayEnabled(bool enabled)
{
    m_impl->common._mediaAutoplayEnabled = enabled;
    ApplyMediaAutoplayConfiguration();

    if (m_impl->_webview != nil)
        [m_impl->_webview reload];
}

void InfiniFrameWindow::SetUserAgent(const char* userAgent)
{
    m_impl->SetUserAgent(userAgent);

    if (m_impl->_webview != nil)
        [m_impl->_webview reload];
}

void InfiniFrameWindow::SetZoomEnabled(bool enabled)
{
    m_impl->common._zoomEnabled = enabled;
    if (m_impl->_webview != nil) {
        InfiniFrameWebView* webView = (InfiniFrameWebView*)m_impl->_webview;
        [webView setInfiniFrameZoomEnabled:enabled ? YES : NO];
    }
}

void InfiniFrameWindow::SetStatusBarEnabled(bool enabled)
{
    // WKWebView has no native status bar concept — this is a WebView2-only feature.
    // The flag is stored for API consistency but has no visible effect on macOS.
    m_impl->common._statusBarEnabled = enabled;
}

void InfiniFrameWindow::SetBrowserShortcutsEnabled(bool enabled)
{
    m_impl->common._browserShortcutsEnabled = enabled;
    if (m_impl->_webview == nil)
        return;
    @autoreleasepool {
        NSString *enabledStr = enabled ? @"true" : @"false";
        NSString *payload = [NSString stringWithFormat:@"{\"enabled\":%@}", enabledStr];
        NSString *escapedPayload = [
            [[NSString alloc]
                initWithData:[NSJSONSerialization dataWithJSONObject:@[payload] options:0 error:nil]
                encoding:NSUTF8StringEncoding] autorelease];
        // Strip surrounding quotes added by NSJSONSerialization array wrapping.
        escapedPayload = [escapedPayload substringWithRange:NSMakeRange(1, [escapedPayload length] - 2)];
        NSString *envelope = [NSString stringWithFormat:
            @"{\"version\":1,\"messageId\":\"__infiniframe:browser:setBrowserShortcutsEnabled\",\"payload\":\"%@\"}",
            escapedPayload];
        std::string envelopeStr = [envelope UTF8String];
        SendWebMessage(envelopeStr.c_str());
    }
}

void InfiniFrameWindow::SetIconFile(const char* filename)
{
    NSString* path = RequireUtf8String(filename, "filename");
    NSImage* icon = [[NSImage alloc] initWithContentsOfFile: path];
    if (icon != nil)
        [[m_impl->_window standardWindowButton: NSWindowDocumentIconButton] setImage: icon];
    [icon release];

    m_impl->common._iconFileName = filename ? filename : "";
}

void InfiniFrameWindow::SetFullScreen(bool fullScreen)
{
    constexpr auto FullScreenTransitionWatchdog = std::chrono::seconds(2);
    const bool previousRequestedFullScreen = m_impl->_requestedFullScreen;
    m_impl->_requestedFullScreen = fullScreen;
    if (m_impl->_isClosingOrClosed)
        return;

    bool isFullScreen = ([m_impl->_window styleMask] & NSWindowStyleMaskFullScreen) != 0;
    if (m_impl->_fullScreenTransitionInProgress) {
        const bool transitionTimedOut =
            std::chrono::steady_clock::now() - m_impl->_fullScreenTransitionStartedAt >=
            FullScreenTransitionWatchdog;

        // AppKit can update the style mask before delivering the matching didEnter/didExit
        // notification. If the caller now requests the opposite of the observed state, the
        // previous transition has reached its visible endpoint but our callback state is stale.
        // Do not swallow a reverse request indefinitely. Also recover if AppKit never sends
        // the matching completion/failure notification.
        if (!transitionTimedOut &&
            (fullScreen == isFullScreen || fullScreen == previousRequestedFullScreen))
            return;

        m_impl->_fullScreenTransitionInProgress = false;
        m_impl->_fullScreenTransitionRequestedByApi = false;
    }

    if (fullScreen != isFullScreen) {
        m_impl->_fullScreenTransitionInProgress = true;
        m_impl->_fullScreenTransitionRequestedByApi = true;
        m_impl->_fullScreenTransitionStartedAt = std::chrono::steady_clock::now();
        [m_impl->_window toggleFullScreen:nil];
    }
}

void InfiniFrameWindow::OnFullScreenTransitionStarted(bool fullScreen)
{
    if (!m_impl->_fullScreenTransitionInProgress) {
        m_impl->_fullScreenTransitionInProgress = true;
        m_impl->_fullScreenTransitionRequestedByApi = false;
        m_impl->_requestedFullScreen = fullScreen;
        m_impl->_fullScreenTransitionStartedAt = std::chrono::steady_clock::now();
    }
}

void InfiniFrameWindow::OnFullScreenTransitionCompleted()
{
    bool wasRequestedByApi = m_impl->_fullScreenTransitionRequestedByApi;
    m_impl->_fullScreenTransitionInProgress = false;
    m_impl->_fullScreenTransitionRequestedByApi = false;
    bool isFullScreen = ([m_impl->_window styleMask] & NSWindowStyleMaskFullScreen) != 0;
    if (!wasRequestedByApi) {
        // Respect transitions initiated by AppKit itself (for example, the green window
        // button) instead of forcing the last API-requested state back onto the window.
        m_impl->_requestedFullScreen = isFullScreen;
    }

    if (m_impl->_isClosingOrClosed)
        return;

    if (!wasRequestedByApi)
        return;

    // AppKit transitions asynchronously. Apply the latest requested state only after the
    // current animation finishes, rather than toggling against an intermediate style mask.
    SetFullScreen(m_impl->_requestedFullScreen);
}

void InfiniFrameWindow::OnFullScreenTransitionFailed()
{
    m_impl->_fullScreenTransitionInProgress = false;
    m_impl->_fullScreenTransitionRequestedByApi = false;
    m_impl->_requestedFullScreen =
        ([m_impl->_window styleMask] & NSWindowStyleMaskFullScreen) != 0;
}

void InfiniFrameWindow::SetMinimized(bool minimized)
{
    if (m_impl->_window.isMiniaturized == minimized) return;

    if (minimized) {
        // AppKit can ignore miniaturize while the app is still activating. Match the
        // explicit front/key sequence used when showing a newly created window.
        [NSApp activateIgnoringOtherApps:YES];
        [m_impl->_window makeKeyAndOrderFront:nil];
        [m_impl->_window orderFrontRegardless];
        [m_impl->_window makeKeyWindow];
        [m_impl->_window miniaturize: nullptr];
    } else
        [m_impl->_window deminiaturize: nullptr];

}

void InfiniFrameWindow::SetMaximized(bool maximized)
{
    if (maximized) {
        // AppKit's standard zoom button can maximize independently of the frame-based
        // maximize state tracked below. Do not overwrite that native restore frame.
        if (m_impl->_preMaximizedWidth > 0 || [m_impl->_window isZoomed])
            return;

        NSRect window = [m_impl->_window frame];
        m_impl->_preMaximizedWidth = window.size.width;
        m_impl->_preMaximizedHeight = window.size.height;
        m_impl->_preMaximizedXPosition = window.origin.x;
        m_impl->_preMaximizedYPosition = window.origin.y;

        NSScreen* targetScreen = [m_impl->_window screen];
        if (targetScreen == nil)
            targetScreen = [NSScreen mainScreen];
        NSRect screen = [targetScreen visibleFrame];
        [m_impl->_window setFrame: NSMakeRect(screen.origin.x, screen.origin.y,
                                              screen.size.width, screen.size.height)
                          display: YES];
        InvokeMaximized();
        return;
    }

    if (m_impl->_preMaximizedWidth > 0 && m_impl->_preMaximizedHeight > 0) {
        // If AppKit zoomed the window while InfiniFrame had its own restore frame,
        // clear AppKit's zoom state before applying the saved frame.
        if ([m_impl->_window isZoomed])
            [m_impl->_window zoom:nil];

        [m_impl->_window setFrame: NSMakeRect(m_impl->_preMaximizedXPosition,
                                              m_impl->_preMaximizedYPosition,
                                              m_impl->_preMaximizedWidth,
                                              m_impl->_preMaximizedHeight)
                          display: YES];
        m_impl->_preMaximizedWidth = 0;
        m_impl->_preMaximizedHeight = 0;
        InvokeRestored();
        return;
    }

    // A pooled NSWindow can retain AppKit's zoom state even though this logical window
    // has no frame-based restore dimensions.
    if ([m_impl->_window isZoomed]) {
        [m_impl->_window zoom:nil];
        InvokeRestored();
    }
}

void InfiniFrameWindow::SetPosition(int x, int y)
{
    NSRect frame = [m_impl->_window frame];
    int height = static_cast<int>(roundf(frame.size.height));

    auto left = static_cast<CGFloat>(x);
    auto top = infiniframe::macos::ToCocoaWindowOriginY(static_cast<CGFloat>(y), static_cast<CGFloat>(height));

    [m_impl->_window setFrameOrigin: CGPointMake(left, top)];
}

void InfiniFrameWindow::SetResizable(bool resizable)
{
    if (resizable)
        m_impl->_window.styleMask |= NSWindowStyleMaskResizable;
    else
        m_impl->_window.styleMask &= ~NSWindowStyleMaskResizable;
}

void InfiniFrameWindow::SetSize(int width, int height)
{
    width = width > MAX_WINDOW_DIMENSION ? MAX_WINDOW_DIMENSION : width;
    height = height > MAX_WINDOW_DIMENSION ? MAX_WINDOW_DIMENSION : height;

    if (width > m_impl->_window.maxSize.width) width = m_impl->_window.maxSize.width;
    if (height > m_impl->_window.maxSize.height) height = m_impl->_window.maxSize.height;
    if (width < m_impl->_window.minSize.width) width = m_impl->_window.minSize.width;
    if (height < m_impl->_window.minSize.height) height = m_impl->_window.minSize.height;

    NSRect frame = [m_impl->_window frame];
    CGFloat oldHeight = frame.size.height;
    frame.size = CGSizeMake(static_cast<CGFloat>(width), static_cast<CGFloat>(height));
    frame.origin.y -= static_cast<CGFloat>(height) - oldHeight;

    [m_impl->_window setFrame: frame display: true];
}

void InfiniFrameWindow::SetMinSize(int width, int height)
{
    width = width > MAX_WINDOW_DIMENSION ? MAX_WINDOW_DIMENSION : width;
    height = height > MAX_WINDOW_DIMENSION ? MAX_WINDOW_DIMENSION : height;

    [m_impl->_window setMinSize: NSMakeSize(width, height)];
}

void InfiniFrameWindow::SetMaxSize(int width, int height)
{
    width = width > MAX_WINDOW_DIMENSION ? MAX_WINDOW_DIMENSION : width;
    height = height > MAX_WINDOW_DIMENSION ? MAX_WINDOW_DIMENSION : height;

    [m_impl->_window setMaxSize: NSMakeSize(width, height)];
}

void InfiniFrameWindow::SetTitle(const char* title)
{
    m_impl->common._windowTitle = title ? title : "";
    [m_impl->_window setTitle:RequireUtf8String(title, "title")];
}

void InfiniFrameWindow::SetTopmost(bool topmost)
{
    if (topmost) [m_impl->_window setLevel: NSFloatingWindowLevel];
    else [m_impl->_window setLevel: NSNormalWindowLevel];
}

void InfiniFrameWindow::SetZoom(int zoom)
{
    // Software guard: respect EnableZoom(false) to match cross-platform API semantics.
    if (!m_impl->common._zoomEnabled)
        return;

    // Clamp to valid range (25-500%) to match Windows/Linux behavior.
    if (zoom < 25 || zoom > 500)
        return;

    m_impl->_zoom = zoom;
    CGFloat newZoom = zoom / 100.0;
    [m_impl->_webview setMagnification: newZoom];
}

void InfiniFrameWindow::SetFocused()
{
    if (!m_impl->_window || m_impl->_isClosingOrClosed) return;

    if ([m_impl->_window isMiniaturized]) {
        m_impl->_focusAfterDeminiaturize = true;
        [m_impl->_window deminiaturize:nil];
        return;
    }

    m_impl->_focusAfterDeminiaturize = false;
    [NSApp activateIgnoringOtherApps: YES];
    [m_impl->_window makeKeyAndOrderFront: m_impl->_window];
    [m_impl->_window orderFrontRegardless];
    [m_impl->_window makeKeyWindow];
}

void InfiniFrameWindow::OnWindowDeminiaturized()
{
    if (m_impl->_isClosingOrClosed)
        return;

    InvokeRestored();
    if (!m_impl->_focusAfterDeminiaturize)
        return;

    m_impl->_focusAfterDeminiaturize = false;
    SetFocused();
}

bool InfiniFrameWindow::IsClosingOrClosed() const
{
    return m_impl->_isClosingOrClosed;
}

void InfiniFrameWindow::SetBackgroundColor(uint8_t r, uint8_t g, uint8_t b, uint8_t a)
{
    m_impl->common._backgroundColorR = r;
    m_impl->common._backgroundColorG = g;
    m_impl->common._backgroundColorB = b;
    m_impl->common._backgroundColorA = a;

    if (m_impl->_webview == nil)
        return;

    CGFloat cr = r / 255.0;
    CGFloat cg = g / 255.0;
    CGFloat cb = b / 255.0;
    CGFloat ca = a / 255.0;
    NSColor* nsColor = [NSColor colorWithCalibratedRed:cr green:cg blue:cb alpha:ca];
    [m_impl->_window setOpaque:(a == 255) ? YES : NO];
    [m_impl->_window setBackgroundColor:nsColor];
    [m_impl->_webview setUnderPageBackgroundColor:nsColor];
}
