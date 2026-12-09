// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame.NativeBridge.Delegates;
using InfiniFrame.NativeBridge.Parameters.Window;
using NativeCustomSchemeResponse = InfiniFrame.NativeBridge.Delegates.CustomSchemeResponseDescriptor;

namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>
///     Defines event handlers and lifecycle callbacks for an InfiniFrame window.
/// </summary>
public interface IInfiniFrameEvents : IHasInfiniFrameEventsStore {
    /// <summary>
    ///     Called when the window receives focus.
    /// </summary>
    void OnFocusIn();

    /// <summary>
    ///     Called when the window loses focus.
    /// </summary>
    void OnFocusOut();

    /// <summary>
    ///     Called when the window's location on screen changes.
    /// </summary>
    /// <param name="left">The new left position in pixels.</param>
    /// <param name="top">The new top position in pixels.</param>
    void OnLocationChanged(int left, int top);

    /// <summary>
    ///     Called when the window is maximized.
    /// </summary>
    void OnMaximized();

    /// <summary>
    ///     Called when the window is minimized.
    /// </summary>
    void OnMinimized();

    /// <summary>
    ///     Called when the window is restored from a minimized or maximized state.
    /// </summary>
    void OnRestored();

    /// <summary>
    ///     Called when the window's size changes.
    /// </summary>
    /// <param name="width">The new width in pixels.</param>
    /// <param name="height">The new height in pixels.</param>
    void OnSizeChanged(int width, int height);

    /// <summary>
    ///     Processes an incoming web message from the web view.
    /// </summary>
    /// <param name="message">The message content received from the web view.</param>
    /// <param name="origin">The origin of the message, if available.</param>
    /// <remarks>
    ///     Application messages must use the versioned InfiniFrame JSON envelope and are
    ///     routed by command and message ID. Malformed, non-envelope, unsupported-version,
    ///     and oversized messages are logged and rejected. Blazor WebView's internal
    ///     <c>__bwv:</c> transport is passed through separately.
    /// </remarks>
    void OnWebMessageReceived(string message, string? origin = null);

    /// <summary>
    ///     Called after the window has been closed.
    /// </summary>
    void OnWindowClosed();

    /// <summary>
    ///     Called when the window is about to close, allowing cancellation of the close operation.
    /// </summary>
    /// <returns>A byte indicating whether the close should be canceled (non-zero) or allowed (zero).</returns>
    byte OnWindowClosing();

    /// <summary>
    ///     Called when a close operation has been requested on the window.
    /// </summary>
    void OnWindowClosingRequested();

    /// <summary>
    ///     Called after the native window has been created.
    /// </summary>
    void OnWindowCreated();

    /// <summary>
    ///     Called before the native window is created.
    /// </summary>
    void OnWindowCreating();

    /// <summary>
    ///     Called by the native layer when navigation is starting.
    /// </summary>
    /// <param name="url">The target URL of the navigation.</param>
    /// <param name="isUserInitiated">Non-zero if the user initiated the navigation.</param>
    /// <param name="isRedirect">Non-zero if the navigation is the result of a redirect.</param>
    /// <param name="isMainFrame">Non-zero if the navigation is in the main frame.</param>
    /// <returns>0 to allow, 1 to cancel.</returns>
    byte OnNavigationStarting(string url, int isUserInitiated, int isRedirect, int isMainFrame);

    /// <summary>
    ///     Handles a custom scheme URL request and returns the response data.
    /// </summary>
    /// <param name="url">The URL being requested.</param>
    /// <param name="response">Caller-owned ABI descriptor populated with an explicitly owned response.</param>
    /// <returns>Non-zero if a response was produced; otherwise zero.</returns>
    int OnCustomScheme(string url, ref NativeCustomSchemeResponse response);

    /// <summary>
    ///     Populates this event store from a builder's event store.
    /// </summary>
    /// <param name="builder">The builder event store to copy from.</param>
    internal void PopulateFromBuilderEventStore(IInfiniFrameEventsStore builder);

    /// <summary>
    ///     Assigns the event callbacks to the native parameters structure.
    /// </summary>
    /// <param name="nativeParameters">The native parameters to assign callbacks to.</param>
    internal void AssignToNativeParameters(ref InfiniFrameNativeWindowParameters nativeParameters);

    /// <summary>
    ///     Assigns the window reference to this events instance.
    /// </summary>
    /// <param name="window">The window to assign.</param>
    internal void AssignToWindow(IInfiniFrameWindow window);

    /// <summary>
    ///     Assigns default event callbacks that handle the basic window lifecycle.
    /// </summary>
    internal void AssignDefaultEventCallbacks();

    /// <summary>
    ///     Releases managed callback roots that are kept alive for native interop callback lifetime.
    /// </summary>
    internal void ReleaseNativeCallbackRoot();
}
