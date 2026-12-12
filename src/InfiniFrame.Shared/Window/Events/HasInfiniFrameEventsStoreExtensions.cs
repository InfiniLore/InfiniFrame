// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Drawing;
using InfiniFrame.DragDrop;
using InfiniFrame.NativeBridge;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>
///     Provides extension methods for registering event handlers on objects that have an events store.
/// </summary>
public static class HasInfiniFrameEventsStoreExtensions {
    /// <summary>
    ///     Registers a handler invoked when the window location changes.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window and new location.</param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterLocationChangedHandler<T>(this T obj, Action<IInfiniFrameWindow, Point> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WindowLocationChanged.Add(handler);
        return obj;
    }

    /// <summary>
    ///     Registers a handler invoked when the window size changes.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window and new size.</param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterSizeChangedHandler<T>(this T obj, Action<IInfiniFrameWindow, Size> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WindowSizeChanged.Add(handler);
        return obj;
    }

    /// <summary>
    ///     Registers a handler invoked when the window receives focus.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window.</param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterFocusInHandler<T>(this T obj, Action<IInfiniFrameWindow> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WindowFocusIn.Add(handler);
        return obj;
    }

    /// <summary>
    ///     Registers a handler invoked when the window is maximized.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window.</param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterMaximizedHandler<T>(this T obj, Action<IInfiniFrameWindow> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WindowMaximized.Add(handler);
        return obj;
    }

    /// <summary>
    ///     Registers a handler invoked when the window is restored.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window.</param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterRestoredHandler<T>(this T obj, Action<IInfiniFrameWindow> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WindowRestored.Add(handler);
        return obj;
    }

    /// <summary>
    ///     Registers a handler invoked when the window loses focus.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window.</param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterFocusOutHandler<T>(this T obj, Action<IInfiniFrameWindow> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WindowFocusOut.Add(handler);
        return obj;
    }

    /// <summary>
    ///     Registers a handler invoked when the window is minimized.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window.</param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterMinimizedHandler<T>(this T obj, Action<IInfiniFrameWindow> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WindowMinimized.Add(handler);
        return obj;
    }

    /// <summary>
    ///     Registers a pass-through handler used by Blazor WebView for its internal
    ///     <c>__bwv:</c> transport messages.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window and message string.</param>
    /// <remarks>
    ///     This is not a general raw-WebView callback: ordinary InfiniFrame Post/Get envelopes
    ///     are routed to their ID-specific handlers, and malformed/non-envelope messages are
    ///     It is not a general raw-WebView callback: ordinary InfiniFrame Post/Get envelopes
    ///     are routed to their ID-specific handlers, and malformed/non-envelope messages are
    ///     rejected before this event. Use <see cref="RegisterWebMessagePostHandler{T}"/> or
    ///     <see cref="RegisterWebMessageGetHandler{T}"/> for application messages.
    /// </remarks>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterWebMessageReceivedHandler<T>(this T obj, Action<IInfiniFrameWindow, string> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WebMessageReceived.Add((window, payload) => handler(window, payload.Message));
        return obj;
    }

    /// <summary>
    ///     Registers a raw text-message handler. Messages sent with <c>host.postText</c> are delivered without
    ///     envelope parsing; the handler is responsible for interpreting any application-defined framing.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window, raw message, and origin.</param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterRawWebMessageReceivedHandler<T>(
        this T obj,
        Action<IInfiniFrameWindow, string, string?> handler
    ) where T : IHasInfiniFrameEventsStore {
        ArgumentNullException.ThrowIfNull(obj);
        ArgumentNullException.ThrowIfNull(handler);
        obj.EventsStore.RawWebMessageReceived.Add(
            (window, payload) => handler(window, payload.Message, payload.Origin)
        );
        return obj;
    }

    /// <summary>Registers a handler for arbitrary bytes sent with <c>host.postBytes</c>.</summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler receives the owned payload and its origin, if available.</param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterBinaryWebMessageReceivedHandler<T>(
        this T obj,
        Action<IInfiniFrameWindow, byte[], string?> handler
    ) where T : IHasInfiniFrameEventsStore {
        ArgumentNullException.ThrowIfNull(obj);
        ArgumentNullException.ThrowIfNull(handler);
        obj.EventsStore.BinaryWebMessageReceived.Add(
            (window, payload) => handler(window, payload.Message, payload.Origin)
        );
        return obj;
    }

    /// <summary>
    ///     Registers a handler for web messages that resolves a service before invocation.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window, message, and resolved service.</param>
    /// <remarks>Receives Blazor's pass-through transport messages, not application Post/Get envelopes.</remarks>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <typeparam name="TService">The type of the service to resolve.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterWebMessageReceivedHandler<T, TService>(this T obj, Action<IInfiniFrameWindow, string, TService> handler) where TService : notnull where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WebMessageReceived.AddWithServiceResolving<TService>((window, payload, service) => handler(window, payload.Message, service));
        return obj;
    }

    /// <summary>
    ///     Registers a handler for web messages that includes the message origin.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window, message, and origin.</param>
    /// <remarks>Receives Blazor's pass-through transport messages, not application Post/Get envelopes.</remarks>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterWebMessageReceivedHandler<T>(this T obj, Action<IInfiniFrameWindow, string, string?> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WebMessageReceived.Add((window, payload) => handler(window, payload.Message, payload.Origin));
        return obj;
    }

    /// <summary>
    ///     Registers a handler for web messages that includes the origin and resolves a service before invocation.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window, message, origin, and resolved service.</param>
    /// <remarks>Receives Blazor's pass-through transport messages, not application Post/Get envelopes.</remarks>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <typeparam name="TService">The type of the service to resolve.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterWebMessageReceivedHandler<T, TService>(this T obj, Action<IInfiniFrameWindow, string, string?, TService> handler) where TService : notnull where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WebMessageReceived.AddWithServiceResolving<TService>((window, payload, service) => handler(window, payload.Message, payload.Origin, service));
        return obj;
    }

    /// <summary>
    ///     Registers a handler that determines whether a navigation should be allowed or canceled.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">
    ///     The handler to invoke with the window and navigation args, returning a
    ///     <see cref="NavigationStartingResult" />.
    /// </param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterNavigationStartingHandler<T>(this T obj, Func<IInfiniFrameWindow, NavigationStartingEvent, NavigationStartingResult> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.NavigationStarting.Add(handler);
        return obj;
    }

    /// <summary>
    ///     Registers a handler invoked when the window closing is requested.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window.</param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterWindowClosingRequestedHandler<T>(this T obj, Action<IInfiniFrameWindow> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WindowClosingRequested.Add(handler);
        return obj;
    }

    /// <summary>
    ///     Registers a handler that determines whether the window should close.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">
    ///     The handler to invoke with the window and event args, returning a
    ///     <see cref="WindowClosingResult" />.
    /// </param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterWindowClosingHandler<T>(this T obj, Func<IInfiniFrameWindow, EventArgs?, WindowClosingResult> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.Closing.Add(handler);
        return obj;
    }

    /// <summary>
    ///     Registers a handler invoked when the window is being created.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window.</param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterWindowCreatingHandler<T>(this T obj, Action<IInfiniFrameWindow> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WindowCreating.Add(handler);
        return obj;
    }

    /// <summary>
    ///     Registers a handler invoked when the window has been created.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window.</param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterWindowCreatedHandler<T>(this T obj, Action<IInfiniFrameWindow> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WindowCreated.Add(handler);
        return obj;
    }

    /// <summary>
    ///     Registers a handler invoked when the window has been closed.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window.</param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterWindowClosedHandler<T>(this T obj, Action<IInfiniFrameWindow> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WindowClosed.Add(handler);
        return obj;
    }

    /// <summary>
    ///     Registers user-defined custom schemes (other than 'http', 'https' and 'file') and handler methods to receive
    ///     callbacks
    ///     when the native browser control encounters them.
    /// </summary>
    /// <remarks>
    ///     Only 16 custom schemes can be registered before initialization. Additional handlers can be added after
    ///     initialization.
    /// </remarks>
    /// <returns>
    ///     Returns the current <see cref="IInfiniFrameWindow" /> instance.
    /// </returns>
    /// <param name="builder">The builder of the window</param>
    /// <param name="scheme">The custom scheme</param>
    /// <param name="handler">
    ///     <see cref="EventHandler" />
    /// </param>
    /// <exception cref="ArgumentException">Thrown if no scheme or handler was provided</exception>
    /// <exception cref="InvalidOperationException">Thrown if more than 16 custom schemes were set</exception>
    public static IInfiniFrameWindowBuilder RegisterCustomSchemeHandler(this IInfiniFrameWindowBuilder builder, string scheme, Func<IInfiniFrameWindow, string, (Stream? Data, string? ContentType)> handler) {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        ArgumentNullException.ThrowIfNull(handler);

        string schemeLower = scheme.ToLowerInvariant();
        ValidateCustomSchemeCapacity(builder.EventsStore, schemeLower);
        AddDefaultCustomSchemeOptions(builder.EventsStore, schemeLower);
        builder.EventsStore.CustomScheme.Add(schemeLower, handler);

        return builder;
    }

    /// <summary>
    ///     Registers a request-aware custom scheme handler and its per-scheme security options.
    /// </summary>
    /// <remarks>
    ///     Security registration options are applied during window creation. On WKWebView, secure-context and
    ///     authority-component controls are not exposed by the platform; CORS headers are still handled by InfiniFrame.
    /// </remarks>
    /// <param name="builder">The window builder.</param>
    /// <param name="scheme">The custom scheme name.</param>
    /// <param name="options">Explicit authority, secure-context, and allowed-origin settings.</param>
    /// <param name="handler">The synchronous request handler.</param>
    /// <returns>The builder for chaining.</returns>
    public static IInfiniFrameWindowBuilder RegisterCustomSchemeHandler(
        this IInfiniFrameWindowBuilder builder,
        string scheme,
        CustomSchemeOptions options,
        Func<IInfiniFrameWindow, CustomSchemeRequest, CustomSchemeResponse> handler
    ) {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(handler);

        string schemeLower = scheme.ToLowerInvariant();
        ValidateCustomSchemeOptions(options);
        ValidateCustomSchemeCapacity(builder.EventsStore, schemeLower);
        builder.EventsStore.CustomSchemeRegistrationOptions.Add(schemeLower, CopyCustomSchemeOptions(options));
        builder.EventsStore.CustomSchemeRequestHandlers.Add(schemeLower, handler);
        return builder;
    }

    /// <summary>Registers a bounded, request-aware custom-scheme handler with default security settings.</summary>
    public static IInfiniFrameWindowBuilder RegisterCustomSchemeRequestHandler(
        this IInfiniFrameWindowBuilder builder,
        string scheme,
        Func<IInfiniFrameWindow, CustomSchemeRequest, CustomSchemeResponse> handler
    ) {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        ArgumentNullException.ThrowIfNull(handler);

        string schemeLower = scheme.ToLowerInvariant();
        ValidateCustomSchemeCapacity(builder.EventsStore, schemeLower);
        AddDefaultCustomSchemeOptions(builder.EventsStore, schemeLower);
        builder.EventsStore.CustomSchemeRequestHandlers.Add(schemeLower, handler);
        return builder;
    }

    /// <summary>
    ///     Registers a URI-only handler with explicit per-scheme security options.
    /// </summary>
    public static IInfiniFrameWindowBuilder RegisterCustomSchemeHandler(
        this IInfiniFrameWindowBuilder builder,
        string scheme,
        CustomSchemeOptions options,
        Func<IInfiniFrameWindow, string, (Stream? Data, string? ContentType)> handler
    ) {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(handler);

        string schemeLower = scheme.ToLowerInvariant();
        ValidateCustomSchemeOptions(options);
        ValidateCustomSchemeCapacity(builder.EventsStore, schemeLower);
        builder.EventsStore.CustomSchemeRegistrationOptions.Add(schemeLower, CopyCustomSchemeOptions(options));
        builder.EventsStore.CustomScheme.Add(schemeLower, handler);
        return builder;
    }

    /// <summary>
    ///     Registers a custom scheme handler on an already-initialized window.
    /// </summary>
    /// <param name="window">The window instance.</param>
    /// <param name="scheme">The custom scheme name.</param>
    /// <param name="handler">The handler to invoke when the scheme is encountered.</param>
    /// <returns>The current <see cref="IInfiniFrameWindow" /> instance.</returns>
    public static IInfiniFrameWindow RegisterCustomSchemeHandler(this IInfiniFrameWindow window, string scheme, Func<IInfiniFrameWindow, string, (Stream? Data, string? ContentType)> handler) {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        ArgumentNullException.ThrowIfNull(handler);
        string schemeLower = scheme.ToLowerInvariant();

        ILogger logger = window.ServiceProvider?.GetService(typeof(ILogger)) as ILogger ?? NullLogger.Instance;

        NativeInvoke.InvokeSyncWithValidation(
            logger,
            window,
            window.ManagedThreadId,
            InfiniFrameNative.AddCustomSchemeName,
            schemeLower
        );
        AddDefaultCustomSchemeOptions(window.Events.EventsStore, schemeLower);
        window.Events.EventsStore.CustomScheme.Add(schemeLower, handler);
        return window;
    }

    /// <summary>Registers a bounded, request-aware custom-scheme handler on an initialized window.</summary>
    /// <remarks>
    ///     Native scheme security options are fixed at window creation. Use the builder overload when those options
    ///     need to be configured.
    /// </remarks>
    public static IInfiniFrameWindow RegisterCustomSchemeRequestHandler(
        this IInfiniFrameWindow window,
        string scheme,
        Func<IInfiniFrameWindow, CustomSchemeRequest, CustomSchemeResponse> handler
    ) {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentException.ThrowIfNullOrWhiteSpace(scheme);
        ArgumentNullException.ThrowIfNull(handler);
        string schemeLower = scheme.ToLowerInvariant();

        ILogger logger = window.ServiceProvider?.GetService(typeof(ILogger)) as ILogger ?? NullLogger.Instance;
        NativeInvoke.InvokeSyncWithValidation(
            logger,
            window,
            window.ManagedThreadId,
            InfiniFrameNative.AddCustomSchemeName,
            schemeLower
        );
        AddDefaultCustomSchemeOptions(window.Events.EventsStore, schemeLower);
        window.Events.EventsStore.CustomSchemeRequestHandlers.Add(schemeLower, handler);
        return window;
    }

    private static void ValidateCustomSchemeCapacity(IInfiniFrameEventsStore eventsStore, string scheme) {
        HashSet<string> registeredSchemes = eventsStore.CustomScheme.Snapshot.Keys
            .Concat(eventsStore.CustomSchemeRequestHandlers.Snapshot.Keys)
            .ToHashSet(StringComparer.Ordinal);
        if (!registeredSchemes.Contains(scheme) && registeredSchemes.Count >= 16)
            throw new InvalidOperationException(
                "No more than 16 custom schemes can be set prior to initialization. Additional handlers can be added after initialization."
            );
    }

    private static void AddDefaultCustomSchemeOptions(IInfiniFrameEventsStore eventsStore, string scheme) {
        if (!eventsStore.CustomSchemeRegistrationOptions.ContainsKey(scheme))
            eventsStore.CustomSchemeRegistrationOptions.Add(scheme, GetDefaultCustomSchemeOptions(scheme));
    }

    private static CustomSchemeOptions GetDefaultCustomSchemeOptions(string scheme)
        => string.Equals(scheme, "app", StringComparison.OrdinalIgnoreCase)
            ? CustomSchemeOptions.ApplicationDefaults
            : new CustomSchemeOptions();

    private static CustomSchemeOptions CopyCustomSchemeOptions(CustomSchemeOptions options)
        => options with {
            AllowedOrigins = Array.AsReadOnly(options.AllowedOrigins.ToArray())
        };

    private static void ValidateCustomSchemeOptions(CustomSchemeOptions options) {
        if (options.AllowedOrigins is null)
            throw new ArgumentException("AllowedOrigins cannot be null.", nameof(options));
        if (options.MaximumRequestBodyBytes is <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(options),
                "MaximumRequestBodyBytes must be greater than zero or null."
            );
        if (options.AllowedOrigins.Count > 64)
            throw new ArgumentOutOfRangeException(nameof(options), "No more than 64 custom-scheme origins can be allowed.");

        foreach (string origin in options.AllowedOrigins) {
            if (string.IsNullOrWhiteSpace(origin)
                || !Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri)
                || uri.UserInfo.Length != 0
                || uri.Query.Length != 0
                || uri.Fragment.Length != 0
                || uri.AbsolutePath.Length > 1 && uri.AbsolutePath.Trim('/') != string.Empty) {
                throw new ArgumentException($"Allowed origin '{origin}' is not a valid origin.", nameof(options));
            }
        }

    }

    /// <summary>
    ///     Registers a handler for a valid version-2 InfiniFrame envelope with command
    ///     <c>Post</c> and the specified message identifier.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="messageId">The message identifier to listen for.</param>
    /// <param name="handler">The handler to invoke with the window and posted data.</param>
    /// <remarks>
    ///     Only the envelope's <c>data</c> field is passed to the handler. Non-envelope,
    ///     malformed, unsupported-version, oversized, and <c>Get</c> messages do not invoke it.
    /// </remarks>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterWebMessagePostHandler<T>(this T obj, string messageId, Action<IInfiniFrameWindow, string?> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WebMessagePostData.Add(messageId, handler);
        return obj;
    }

    /// <summary>
    ///     Registers a handler for a valid version-2 InfiniFrame envelope with command
    ///     <c>Get</c> and the specified message identifier.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="messageId">The message identifier to listen for.</param>
    /// <param name="handler">The handler to invoke with the window and request data, returning a response.</param>
    /// <remarks>
    ///     Only the envelope's <c>data</c> field is passed to the handler. Non-envelope,
    ///     malformed, unsupported-version, oversized, and <c>Post</c> messages do not invoke it.
    /// </remarks>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterWebMessageGetHandler<T>(this T obj, string messageId, Func<IInfiniFrameWindow, string?, string?> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.WebMessageGetData.Add(messageId, handler);
        return obj;
    }

    /// <summary>
    ///     Registers a handler invoked when files are dropped onto the window.
    /// </summary>
    /// <param name="obj">The object with an events store.</param>
    /// <param name="handler">The handler to invoke with the window and file drop arguments.</param>
    /// <typeparam name="T">The type of the object with an events store.</typeparam>
    /// <returns>The same instance for chaining.</returns>
    public static T RegisterFileDroppedHandler<T>(this T obj, Action<IInfiniFrameWindow, FileDroppedEventArgs> handler) where T : IHasInfiniFrameEventsStore {
        obj.EventsStore.FileDropped.Add(handler);
        return obj;
    }
}
