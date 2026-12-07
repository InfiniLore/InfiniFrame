// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>
///     Owns the native application lifecycle, registered windows, and application integrations.
/// </summary>
/// <remarks>
///     The canonical implementation is <c>InfiniFrame.Application.InfiniFrameApplication</c>;
///     this interface is in the root <c>InfiniFrame</c> namespace so it can be consumed by
///     shared window and integration APIs. Register windows before starting the application.
///     Each application instance can run once and is disposed when that run ends.
///     Disposing the application disposes its built windows, then integration shutdown
///     actions and the builder-owned service provider. Prefer asynchronous disposal when
///     possible. A native teardown failure is reported and can prevent later cleanup stages.
/// </remarks>
public interface IInfiniFrameApplication : IDisposable, IAsyncDisposable {
    /// <summary>Gets the unique identifier of this application instance.</summary>
    Guid Id { get; }
    /// <summary>Gets the native application handle owned by this instance.</summary>
    IntPtr ApplicationHandle { get; }
    /// <summary>Gets whether shutdown has been requested.</summary>
    bool IsShutdownRequested { get; }
    /// <summary>Raised after all registered windows have been constructed.</summary>
    event Action<IInfiniFrameWindow>? WindowCreated;
    /// <summary>Raised after a window has completed native teardown and is removed from the live set.</summary>
    event Action<IInfiniFrameWindow>? WindowDestroyed;
    /// <summary>Registers an unnamed window to be built when the application starts running.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="configure"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The application has started running or is disposed.</exception>
    void RegisterWindow(Action<IInfiniFrameWindowBuilder> configure);

    /// <summary>Registers a named window to be built when the application starts running.</summary>
    /// <param name="id">A non-empty, non-whitespace, application-local identifier.</param>
    /// <param name="configure">The window configuration callback.</param>
    /// <remarks>Identifiers are compared using ordinal, case-sensitive equality.</remarks>
    /// <exception cref="ArgumentException"><paramref name="id"/> is empty, whitespace, or already registered.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="configure"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The application has started running or is disposed.</exception>
    void RegisterWindow(string id, Action<IInfiniFrameWindowBuilder> configure);

    /// <summary>Gets a currently live, built window by its application-local identifier.</summary>
    /// <exception cref="ArgumentException"><paramref name="id"/> is empty or whitespace.</exception>
    /// <exception cref="InvalidOperationException">Windows have not been built.</exception>
    /// <exception cref="KeyNotFoundException">No currently live window has that identifier.</exception>
    /// <exception cref="ObjectDisposedException">The application has been disposed.</exception>
    IInfiniFrameWindow GetWindow(string id);

    /// <summary>Tries to get a currently live, built window by its application-local identifier.</summary>
    /// <remarks>Returns null before windows are built, for an unknown/closed window, and after disposal.</remarks>
    /// <exception cref="ArgumentException"><paramref name="id"/> is empty or whitespace.</exception>
    IInfiniFrameWindow? TryGetWindow(string id);

    /// <summary>Gets a snapshot of the currently live windows built by this application.</summary>
    IReadOnlyList<IInfiniFrameWindow> Windows { get; }

    /// <summary>
    /// Gets a snapshot of identifiers registered but not yet built; null entries denote unnamed windows.
    /// </summary>
    IReadOnlyList<string?> WindowRegistrations { get; }

    /// <summary>Runs the application once until its windows have closed, then disposes it.</summary>
    /// <remarks>
    ///     Windows requires an STA caller. macOS AppKit work runs on the process main thread,
    ///     whose run loop must remain available. Linux GTK work runs on its native owner thread.
    /// </remarks>
    void Run();

    /// <summary>Runs the application once until its windows have closed, then asynchronously disposes it.</summary>
    /// <param name="ct">Cancels startup or requests shutdown while running.</param>
    /// <remarks>
    ///     Windows registration, window construction, and the native loop use an InfiniFrame-owned
    ///     STA thread. macOS AppKit still requires the process main thread and an available main
    ///     run loop. Linux GTK work remains on its native owner thread. Cancellation during
    ///     integration startup is passed to startup actions; integrations that ignore it can
    ///     delay shutdown. Cancellation after integration startup requests graceful shutdown,
    ///     including when windows are being constructed or the native loop is running.
    /// </remarks>
    Task RunAsync(CancellationToken ct = default);

    /// <summary>Requests shutdown once; repeated requests are harmless.</summary>
    /// <remarks>
    ///     Shutdown during startup does not interrupt a startup action. When startup returns,
    ///     the request is observed and windows are not constructed.
    /// </remarks>
    void Shutdown();

    /// <summary>Requests all currently built windows to close without marking shutdown requested.</summary>
    void CloseAll();
}
