// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Collections.Concurrent;
using System.Drawing;
using System.Runtime.InteropServices;
using InfiniFrame.DragDrop;
using InfiniFrame.NativeBridge.Delegates;
using InfiniFrame.NativeBridge.Parameters.Window;
using InfiniFrame.Utilities;
using Microsoft.Extensions.Logging;

namespace InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>
///     Implementation of <see cref="IInfiniFrameEvents"/> that bridges native window callbacks to managed event handlers,
///     including lifecycle, messaging, custom schemes, and debug events.
/// </summary>
public partial class InfiniFrameEvents : IInfiniFrameEvents {

    // Native receives function pointers during construction. Keep their targets alive until the
    // native window has fully exited its message loop and lifecycle cleanup releases the root.
    private static readonly ConcurrentDictionary<Guid, InfiniFrameEvents> NativeCallbackRoots = new();

    // -----------------------------------------------------------------------------------------------------------------
    // Constructors
    // -----------------------------------------------------------------------------------------------------------------
    public InfiniFrameEvents(IInfiniFrameEventsStore eventsStore, ILogger<InfiniFrameEvents> logger) {
        EventsStore = eventsStore;
        Logger = logger;

        ClosedHandler = () => InvokeNativeCallback("window closed", OnWindowClosed);
        ClosingHandler = () => InvokeNativeCallback("window closing", OnWindowClosing, fallback: static () => (byte)0);
        DebugEventHandler = (kind, message, level, uri, statusCode, timestamp, platformPayload) =>
            InvokeNativeCallback("debug event", callback: () => OnDebugEvent(kind, message, level, uri, statusCode, timestamp, platformPayload));
        FocusInHandler = () => InvokeNativeCallback("window focus in", OnFocusIn);
        FocusOutHandler = () => InvokeNativeCallback("window focus out", OnFocusOut);
        MaximizedHandler = () => InvokeNativeCallback("window maximized", OnMaximized);
        MinimizedHandler = () => InvokeNativeCallback("window minimized", OnMinimized);
        MovedHandler = (left, top) => InvokeNativeCallback("window moved", callback: () => OnLocationChanged(left, top));
        ResizedHandler = (width, height) => InvokeNativeCallback("window resized", callback: () => OnSizeChanged(width, height));
        RestoredHandler = () => InvokeNativeCallback("window restored", OnRestored);
        WebMessageReceivedHandler = (message, origin) => InvokeNativeCallback("web message received", callback: () => OnWebMessageReceived(message, origin));
        WebMessageBytesReceivedHandler = (bytes, length, origin) =>
            InvokeNativeCallback("binary web message received", callback: () => OnWebMessageBytesReceived(bytes, length, origin));
        CustomSchemeHandler = OnCustomSchemeNative;
        NavigationStartingHandler = (url, isUserInitiated, isRedirect, isMainFrame) =>
            InvokeNativeCallback("navigation starting", callback: () => OnNavigationStarting(url, isUserInitiated, isRedirect, isMainFrame), fallback: static () => (byte)0);
        FileDroppedHandler = (pathsPtr, count, x, y) =>
            InvokeNativeCallback("file dropped", callback: () => OnFileDropped(pathsPtr, count, x, y));
    }
    private ILogger<InfiniFrameEvents> Logger { get; }
    private IInfiniFrameWindow? Sender { get; set; }
    private Guid CallbackRootId { get; set; } = Guid.Empty;

    // Keep callback delegates rooted for the native callback lifetime.
    private CppClosedCallback ClosedHandler { get; }
    private CppClosingCallback ClosingHandler { get; }
    private CppDebugEventCallback DebugEventHandler { get; }
    private CppFocusInCallback FocusInHandler { get; }
    private CppFocusOutCallback FocusOutHandler { get; }
    private CppMaximizedCallback MaximizedHandler { get; }
    private CppMinimizedCallback MinimizedHandler { get; }
    private CppMovedCallback MovedHandler { get; }
    private CppResizedCallback ResizedHandler { get; }
    private CppRestoredCallback RestoredHandler { get; }
    private CppWebMessageReceivedCallback WebMessageReceivedHandler { get; }
    private CppWebMessageBytesReceivedCallback WebMessageBytesReceivedHandler { get; }
    private CppWebResourceRequestedCallback CustomSchemeHandler { get; }
    private CppNavigationStartingCallback NavigationStartingHandler { get; }
    private CppFileDroppedCallback FileDroppedHandler { get; }

    /// <inheritdoc cref="IHasInfiniFrameEventsStore.EventsStore" />
    public IInfiniFrameEventsStore EventsStore { get; }

    // -----------------------------------------------------------------------------------------------------------------
    // Methods
    // -----------------------------------------------------------------------------------------------------------------
    /// <summary>
    ///     Binds this event handler to a specific window instance, enabling callback routing for native events.
    /// </summary>
    /// <param name="window">The window instance to bind to.</param>
    public void AssignToWindow(IInfiniFrameWindow window) {
        ArgumentNullException.ThrowIfNull(window);
        if (CallbackRootId != Guid.Empty) {
            NativeCallbackRoots.TryRemove(CallbackRootId, out _);
        }

        Sender = window;
        CallbackRootId = window.Id;
        NativeCallbackRoots[CallbackRootId] = this;
    }

    /// <summary>
    ///     Copies event handlers from a builder's event store into this instance's event store.
    /// </summary>
    /// <param name="builder">The builder event store to copy handlers from.</param>
    public void PopulateFromBuilderEventStore(IInfiniFrameEventsStore builder) {
        builder.CopyTo(EventsStore);
    }

    /// <summary>
    ///     Binds all native callback delegates to the native startup parameters for window creation.
    /// </summary>
    /// <param name="nativeParameters">The native parameters to populate with callback delegates.</param>
    public void AssignToNativeParameters(ref InfiniFrameNativeWindowParameters nativeParameters) {
        // Rebind callbacks to the per-window event instance that has Sender set via CompleteSetup.
        nativeParameters.ClosedHandler = ClosedHandler;
        nativeParameters.ClosingHandler = ClosingHandler;
        nativeParameters.CustomSchemeHandler = CustomSchemeHandler;
        nativeParameters.DebugEventHandler = DebugEventHandler;
        nativeParameters.FocusInHandler = FocusInHandler;
        nativeParameters.FocusOutHandler = FocusOutHandler;
        nativeParameters.MaximizedHandler = MaximizedHandler;
        nativeParameters.MinimizedHandler = MinimizedHandler;
        nativeParameters.MovedHandler = MovedHandler;
        nativeParameters.ResizedHandler = ResizedHandler;
        nativeParameters.RestoredHandler = RestoredHandler;
        nativeParameters.WebMessageReceivedHandler = WebMessageReceivedHandler;
        nativeParameters.WebMessageBytesReceivedHandler = WebMessageBytesReceivedHandler;
        nativeParameters.NavigationStartingHandler = NavigationStartingHandler;
        nativeParameters.FileDroppedHandler = FileDroppedHandler;

        ApplyCustomSchemeNames(ref nativeParameters);
    }

    /// <inheritdoc cref="IInfiniFrameEvents.OnLocationChanged" />
    public void OnLocationChanged(int left, int top) {
        ArgumentNullException.ThrowIfNull(Sender);

        var location = new Point(left, top);
        EventsStore.WindowLocationChanged.Invoke(Sender, location);
    }

    /// <inheritdoc cref="IInfiniFrameEvents.OnSizeChanged" />
    public void OnSizeChanged(int width, int height) {
        ArgumentNullException.ThrowIfNull(Sender);

        var size = new Size(width, height);
        EventsStore.WindowSizeChanged.Invoke(Sender, size);
    }

    /// <inheritdoc cref="IInfiniFrameEvents.OnFocusIn" />
    public void OnFocusIn() {
        ArgumentNullException.ThrowIfNull(Sender);
        EventsStore.WindowFocusIn.Invoke(Sender);
    }

    /// <inheritdoc cref="IInfiniFrameEvents.OnMaximized" />
    public void OnMaximized() {
        ArgumentNullException.ThrowIfNull(Sender);
        EventsStore.WindowMaximized.Invoke(Sender);
    }

    /// <inheritdoc cref="IInfiniFrameEvents.OnRestored" />
    public void OnRestored() {
        ArgumentNullException.ThrowIfNull(Sender);
        EventsStore.WindowRestored.Invoke(Sender);
    }

    /// <inheritdoc cref="IInfiniFrameEvents.OnFocusOut" />
    public void OnFocusOut() {
        ArgumentNullException.ThrowIfNull(Sender);
        EventsStore.WindowFocusOut.Invoke(Sender);
    }

    /// <inheritdoc cref="IInfiniFrameEvents.OnMinimized" />
    public void OnMinimized() {
        ArgumentNullException.ThrowIfNull(Sender);
        EventsStore.WindowMinimized.Invoke(Sender);
    }

    /// <inheritdoc cref="IInfiniFrameEvents.OnWindowClosed" />
    public void OnWindowClosed() {
        ArgumentNullException.ThrowIfNull(Sender);

        Sender.Features.Lifecycle.MarkAsClosed();
        try {
            EventsStore.WindowClosed.Invoke(Sender);
        }
        finally {
            Sender.Features.Lifecycle.MarkClosedCallbacksDelivered();
        }
    }

    /// <inheritdoc cref="IInfiniFrameEvents.OnWindowClosingRequested" />
    public void OnWindowClosingRequested() {
        ArgumentNullException.ThrowIfNull(Sender);
        EventsStore.WindowClosingRequested.Invoke(Sender);
    }

    /// <inheritdoc cref="IInfiniFrameEvents.OnWindowClosing" />
    public byte OnWindowClosing() {
        ArgumentNullException.ThrowIfNull(Sender);

        //C++ handles bool values as a single byte, C# uses 4 bytes
        byte cancel = 0;
        WindowClosingResult[] doNotClose = EventsStore.Closing.Invoke(Sender, null);
        if (doNotClose.Any(r => r == WindowClosingResult.Cancel)) {
            cancel = 1;
            Sender.CancelCloseRequest();
            Sender.Features.Lifecycle.MarkCloseRejected();
        }

        return cancel;
    }

    /// <inheritdoc cref="IInfiniFrameEvents.OnNavigationStarting" />
    public byte OnNavigationStarting(string url, int isUserInitiated, int isRedirect, int isMainFrame) {
        ArgumentNullException.ThrowIfNull(Sender);
        ArgumentNullException.ThrowIfNull(url);

        Logger.LogDebug("Navigation starting: {Url}", url);

        NavigationStartingResult[] results = EventsStore.NavigationStarting.Invoke(
            Sender, new NavigationStartingEvent(url, isUserInitiated != 0, isRedirect != 0, isMainFrame != 0)
        );

        if (results.Any(r => r == NavigationStartingResult.Cancel)) {
            Logger.LogDebug("Navigation canceled by handler: {Url}", url);
            return 1;
        }

        return 0;
    }

    /// <inheritdoc cref="IInfiniFrameEvents.OnWindowCreating" />
    public void OnWindowCreating() {
        ArgumentNullException.ThrowIfNull(Sender);

        EventsStore.WindowCreating.Invoke(Sender);
    }

    /// <inheritdoc cref="IInfiniFrameEvents.OnWindowCreated" />
    public void OnWindowCreated() {
        ArgumentNullException.ThrowIfNull(Sender);

        EventsStore.WindowCreated.Invoke(Sender);
    }

    void IInfiniFrameEvents.ReleaseNativeCallbackRoot() {
        if (CallbackRootId == Guid.Empty) return;

        NativeCallbackRoots.TryRemove(CallbackRootId, out _);
        CallbackRootId = Guid.Empty;
    }

    /// <summary>
    ///     Called when files are dropped onto the window.
    /// </summary>
    /// <param name="pathsPtr">Pointer to an array of file path strings.</param>
    /// <param name="count">Number of file paths.</param>
    /// <param name="x">Screen X coordinate of drop location.</param>
    /// <param name="y">Screen Y coordinate of drop location.</param>
    public void OnFileDropped(IntPtr pathsPtr, int count, int x, int y) {
        ArgumentNullException.ThrowIfNull(Sender);

        var files = new List<string>(count);
        for (int i = 0; i < count; i++) {
            IntPtr pathPtr = Marshal.ReadIntPtr(pathsPtr, i * IntPtr.Size);
            files.Add(Marshal.PtrToStringUTF8(pathPtr) ?? string.Empty);
        }

        var args = new FileDroppedEventArgs(files, new Point(x, y));
        EventsStore.FileDropped.Invoke(Sender, args);
    }

    private void InvokeNativeCallback(string callbackName, Action callback) {
        try {
            callback();
        }
        catch (Exception ex) when (ExceptionsUtility.IsNonFatalException(ex)) {
            // Managed handler exceptions must never cross a reverse P/Invoke boundary.
            Logger.LogError(ex, "Unhandled exception in native callback {CallbackName}", callbackName);
        }
    }

    private TResult InvokeNativeCallback<TResult>(string callbackName, Func<TResult> callback, Func<TResult> fallback) {
        try {
            return callback();
        }
        catch (Exception ex) when (ExceptionsUtility.IsNonFatalException(ex)) {
            // Managed handler exceptions must never cross a reverse P/Invoke boundary.
            Logger.LogError(ex, "Unhandled exception in native callback {CallbackName}", callbackName);
            return fallback();
        }
    }
}
