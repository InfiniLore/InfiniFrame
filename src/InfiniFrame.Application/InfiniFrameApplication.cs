// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame.NativeBridge;
using InfiniFrame.NativeBridge.NativeHandles;
using FluentValidation;
using InfiniFrame.Hosting;
using InfiniFrame.NativeBridge.Parameters.Application;
using InfiniFrame.Utilities;
using InfiniFrame.Window.Builder;
using InfiniFrame.Window.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace InfiniFrame.Application;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>
///     Application-level owner for lazily built InfiniFrame windows and integrations.
/// </summary>
/// <remarks>
///     The canonical concrete application API is in <c>InfiniFrame.Application</c>.
///     Register windows before starting; each instance may be run once and is disposed
///     when that run exits.
/// </remarks>
public sealed class InfiniFrameApplication : IInfiniFrameApplication {
    private readonly ILogger<InfiniFrameApplication> logger;
    private readonly NativeApplicationHandle? _nativeApplicationHandle;
    private readonly InfiniFrameHostedRuntime? _hosted;
    private NativeApplicationHandle _nativeHandle => _nativeApplicationHandle
        ?? throw new InvalidOperationException("An application that uses an external host provider has no in-process native application handle.");

    private readonly Lock _gate = new();

    private readonly List<(
        string? Id,
        Action<IInfiniFrameWindowBuilder>? Configure,
        InfiniFrameWindowBuilder? Builder,
        IServiceProvider? Provider
        )> _registrations = [];
    private readonly List<Func<Task>> _shutdownActions = [];
    private readonly List<Func<CancellationToken, Task>> _startupActions = [];
    private readonly List<Task> _naturalWindowTeardowns = [];
    private readonly Dictionary<string, IInfiniFrameWindow> _windows = new(StringComparer.Ordinal);
    private IServiceProvider? _serviceProvider;
    private int _disposed;
    private int _runState;
    private bool _built;
    private int _shutdownRequested;
    private int _nativeApplicationRegistered;

    /// <inheritdoc />
    public IReadOnlyList<IInfiniFrameWindow> Windows {
        get {
            lock (_gate) {
                return _windows.Values.ToArray();
            }
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<string?> WindowRegistrations {
        get {
            lock (_gate) {
                return _registrations.Select(r => r.Id).ToArray();
            }
        }
    }


    private InfiniFrameApplication(
        ILogger<InfiniFrameApplication> logger,
        ApplicationConfiguration configuration,
        IInfiniFrameHostProvider? hostProvider = null
    ) {
        this.logger = logger;
        if (hostProvider is not null) {
            // The default native application is never constructed (or loaded) for an external host provider.
            if (configuration != new ApplicationConfiguration())
                throw new InvalidOperationException(
                    "Default-engine application settings (WebView2 runtime path, notification registration, AppUserModelId, " +
                    "default notification icon) cannot be combined with an external host provider.");
            InfiniFrameHostedRuntime.Validate(hostProvider);// reject an incompatible provider before latching the process
            InfiniFrameHostSelection.Select(InfiniFrameHostSelection.Kind.Hosted);
            _hosted = new InfiniFrameHostedRuntime(hostProvider, Id);
            return;
        }
        InfiniFrameHostSelection.Select(InfiniFrameHostSelection.Kind.Default);
        InfiniFrameNativeApplicationParameters parameters = configuration.ToNativeParameters();
        new InfiniFrameNativeApplicationParametersValidator().ValidateAndThrow(parameters);

        InfiniFrameNativeInteropStatus status = InfiniFrameNative.ApplicationConstructor(out IntPtr handle);
        if (status != InfiniFrameNativeInteropStatus.Success)
            throw new InfiniFrameNativeInteropException(InfiniFrameNative.GetLastErrorMessage() ?? "Could not create native application.");

        _nativeApplicationHandle = new NativeApplicationHandle(handle);
        InfiniFrameNativeInteropStatus configureStatus = InfiniFrameNative.ApplicationConfigure(
            _nativeHandle.DangerousGetHandle(),
            in parameters
        );

        if (configureStatus == InfiniFrameNativeInteropStatus.Success) return;

        _nativeHandle.Dispose();
        throw new InfiniFrameNativeInteropException(
            InfiniFrameNative.GetLastErrorMessage() ?? "Could not configure native application.");
    }

    /// <summary>
    ///     Creates an application immediately without a dependency-injection container.
    ///     Register windows before calling <see cref="Run"/> or <see cref="RunAsync"/>.
    /// </summary>
    /// <remarks>
    ///     Unlike <see cref="CreateBuilder"/>, this method constructs the native application
    ///     handle immediately. Windows remain unconstructed until the application runs.
    /// </remarks>
    public static InfiniFrameApplication Initialize()
        => new(NullLogger<InfiniFrameApplication>.Instance, new ApplicationConfiguration());

    internal static InfiniFrameApplication Initialize(ApplicationConfiguration configuration, IInfiniFrameHostProvider? hostProvider = null)
        => new(NullLogger<InfiniFrameApplication>.Instance, configuration, hostProvider);

    /// <summary>Creates a managed builder for an InfiniFrame application.</summary>
    /// <param name="args">Optional command-line arguments passed to registered integrations.</param>
    /// <returns>A builder whose <see cref="InfiniFrameApplicationBuilder.Build"/> method creates the application.</returns>
    public static InfiniFrameApplicationBuilder CreateBuilder(string[]? args = null)
        => new(args);

    /// <summary>Creates an application immediately using the supplied logger.</summary>
    /// <param name="logger">The logger used by the application lifecycle.</param>
    /// <returns>A new application with no windows registered.</returns>
    public static InfiniFrameApplication Initialize(ILogger<InfiniFrameApplication> logger) {
        ArgumentNullException.ThrowIfNull(logger);
        return new InfiniFrameApplication(logger, new ApplicationConfiguration());
    }

    public Guid Id { get; } = Guid.NewGuid();
    public IntPtr ApplicationHandle => _hosted is null ? _nativeHandle.DangerousGetHandle() : IntPtr.Zero;

    /// <summary>The external host runtime, when the application selected a host provider.</summary>
    internal InfiniFrameHostedRuntime? HostedRuntime => _hosted;
    public bool IsShutdownRequested => Volatile.Read(ref _shutdownRequested) != 0;
    public event Action<IInfiniFrameWindow>? WindowCreated;
    public event Action<IInfiniFrameWindow>? WindowDestroyed;

    /// <inheritdoc />
    public void RegisterWindow(Action<IInfiniFrameWindowBuilder> configure) {
        ArgumentNullException.ThrowIfNull(configure);
        RegisterWindowCore(null, configure, null);
    }

    /// <inheritdoc />
    public void RegisterWindow(string id, Action<IInfiniFrameWindowBuilder> configure) {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(configure);
        RegisterWindowCore(id, configure, null);
    }

    /// <summary>Registers an unnamed window and returns this application for fluent configuration.</summary>
    public InfiniFrameApplication WithWindow(Action<IInfiniFrameWindowBuilder> configure) {
        RegisterWindow(configure);
        return this;
    }

    /// <summary>Registers a named window and returns this application for fluent configuration.</summary>
    public InfiniFrameApplication WithWindow(string id, Action<IInfiniFrameWindowBuilder> configure) {
        RegisterWindow(id, configure);
        return this;
    }

    /// <inheritdoc />
    public IInfiniFrameWindow GetWindow(string id) {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        lock (_gate) {
            EnsureBuilt();
            return _windows.TryGetValue(id, out IInfiniFrameWindow? window)
                ? window
                : throw new KeyNotFoundException($"Window with id '{id}' was not found.");
        }
    }

    /// <inheritdoc />
    public IInfiniFrameWindow? TryGetWindow(string id) {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        lock (_gate) {
            return _built && _windows.TryGetValue(id, out IInfiniFrameWindow? window) ? window : null;
        }
    }

    /// <summary>
    ///     Runs this application synchronously. Registered windows are constructed immediately
    ///     before the native event loop starts; this application is disposed when the run ends.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    ///     The application has already been run, or this is not a Windows STA thread.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The application was disposed before this run began.</exception>
    /// <remarks>
    ///     An application instance can be run only once. On Windows, call this method from an
    ///     STA thread. On macOS, AppKit work is dispatched to the process main thread, which
    ///     must remain able to service its run loop. On Linux, GTK owns its own native UI thread.
    /// </remarks>
    public void Run() {
        BeginRun();
        try {
            if (_hosted is not null) {
                // The provider owns its native loop; this thread only orchestrates and waits, so no STA is required.
                // Run() deliberately blocks. Use the default task scheduler rather than the blocked caller's context.
                // Task.Run unwraps the returned task; GetResult propagates its exceptions.
                // Asynchronous callers should await RunAsync().
                InfiniFrameHostedRuntime hosted = _hosted;
                Task hostedRun = Task.Run(() => RunHostedAsync(hosted, CancellationToken.None));
                hostedRun.GetAwaiter().GetResult();
                return;
            }
            EnsureWindowsStaThread();
            if (HasRegisteredWindows() || OperatingSystem.IsMacOS())
                RegisterNativeApplication();
            if (IsShutdownRequested) return;

            StartRegisteredComponents();
            if (IsShutdownRequested) return;
            BuildAllWindows();
            if (IsShutdownRequested) {
                CloseAll();
                SignalNativeShutdown();
            }
            RunNativeLoop();
        }
        finally {
            Dispose();
        }
    }

    /// <summary>
    ///     Runs this application asynchronously. Integrations start before registered windows
    ///     are constructed; this application is disposed when the run ends.
    /// </summary>
    /// <param name="ct">Cancels startup or requests shutdown while the application is running.</param>
    /// <exception cref="InvalidOperationException">The application has already been run.</exception>
    /// <exception cref="ObjectDisposedException">The application was disposed before this run began.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before or during integration startup.</exception>
    /// <remarks>
    ///     An application instance can be run only once. Windows are built only after all
    ///     registered integration startup actions complete. Cancellation is forwarded to
    ///     startup actions; integrations that do not honor cancellation can delay shutdown.
    ///     On Windows, window construction and the native loop run on an InfiniFrame-owned STA
    ///     thread. On macOS, AppKit operations run on the process main thread. On Linux, GTK
    ///     operations run on the process-owned GTK thread.
    /// </remarks>
    public async Task RunAsync(CancellationToken ct = default) {
        BeginRun();
        await using CancellationTokenRegistration registration = ct.Register(Shutdown);
        if (_hosted is not null) {
            try {
                ct.ThrowIfCancellationRequested();
                await RunHostedAsync(_hosted, ct).ConfigureAwait(false);
            }
            finally {
                await DisposeAsync().ConfigureAwait(false);
            }
            return;
        }
        Task? uiTask = null;
        try {
            ct.ThrowIfCancellationRequested();
            await StartRegisteredComponentsAsync(ct).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();

            if (OperatingSystem.IsMacOS()) {
                // AppKit and WKWebView require process-main-thread ownership.
                // Register and build windows on the calling thread (the main thread),
                // then run the blocking native wait asynchronously. The native Run()
                // implementation keeps AppKit work on the main run loop while the
                // managed caller remains free to request shutdown.
                var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                try {
                    if (IsShutdownRequested) {
                        completion.TrySetResult();
                    }
                    else {
                        if (HasRegisteredWindows())
                            RegisterNativeApplication();
                        if (IsShutdownRequested) {
                            // Shutdown may have been requested before the native application
                            // was registered. Re-signal it now that the native handle is ready;
                            // the first signal cannot wake a loop that did not exist yet.
                            SignalNativeShutdown();
                            completion.TrySetResult();
                        }
                        else {
                            BuildAllWindows();
                            if (IsShutdownRequested) {
                                CloseAll();
                                SignalNativeShutdown();
                            }

                            var uiThread = new Thread(() => {
                                try {
                                    RunNativeLoop();
                                    completion.TrySetResult();
                                }
                                catch (Exception exception) when (ExceptionsUtility.IsNonFatalException(exception)) {
                                    completion.TrySetException(exception);
                                }
                            }) {
                                IsBackground = true,
                                Name = "InfiniFrame Application macOS Native Loop"
                            };
                            uiThread.Start();
                        }
                    }
                }
                catch (Exception exception) when (ExceptionsUtility.IsNonFatalException(exception)) {
                    completion.TrySetException(exception);
                }

                uiTask = completion.Task;
                await uiTask.ConfigureAwait(false);
            }
            else {
                var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var uiThread = new Thread(() => {
                    try {
                        if (IsShutdownRequested) {
                            completion.TrySetResult();
                            return;
                        }

                        if (HasRegisteredWindows())
                            RegisterNativeApplication();
                        if (IsShutdownRequested) {
                            // Shutdown may have raced registration on the worker thread.
                            SignalNativeShutdown();
                            completion.TrySetResult();
                            return;
                        }

                        BuildAllWindows();
                        if (IsShutdownRequested) {
                            CloseAll();
                            SignalNativeShutdown();
                        }

                        RunNativeLoop();
                        completion.TrySetResult();
                    }
                    catch (Exception exception) when (ExceptionsUtility.IsNonFatalException(exception)) {
                        completion.TrySetException(exception);
                    }
                }) {
                    IsBackground = true,
                    Name = "InfiniFrame Application UI Thread"
                };

                if (OperatingSystem.IsWindows())
                    uiThread.SetApartmentState(ApartmentState.STA);
                uiThread.Start();
                uiTask = completion.Task;
                await uiTask.ConfigureAwait(false);
            }
        }
        finally {
            try {
                if (uiTask is not null)
                    await uiTask.ConfigureAwait(false);
            }
            finally {
                await DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public void Shutdown() {
        if (Volatile.Read(ref _disposed) != 0) return;
        if (Interlocked.Exchange(ref _shutdownRequested, 1) != 0) return;

        if (_hosted is not null) _hosted.RequestShutdown();
        else SignalNativeShutdown();
        CloseAll();
    }

    private void SignalNativeShutdown() {
        // ApplicationShutdown is only valid after ApplicationRegister. Calling it on
        // an unregistered native application can corrupt the native allocator while
        // startup is racing an immediate managed Shutdown request.
        if (Volatile.Read(ref _nativeApplicationRegistered) == 0) return;

        InfiniFrameNative.ApplicationShutdown(_nativeHandle.DangerousGetHandle());
    }

    /// <inheritdoc />
    public void CloseAll() {
        foreach (IInfiniFrameWindow window in Windows.ToArray()) {
            try {
                window.Close();
            }
            catch (Exception exception) when (exception is ObjectDisposedException or InvalidOperationException) {
                logger.LogDebug(exception, "Window was already unavailable during application shutdown");
            }
        }
    }

    private void RegisterNativeApplication() {
        InfiniFrameNativeInteropStatus status = InfiniFrameNative.ApplicationRegister(_nativeHandle.DangerousGetHandle());
        if (status != InfiniFrameNativeInteropStatus.Success)
            throw new InfiniFrameNativeInteropException(
                InfiniFrameNative.GetLastErrorMessage() ?? "Could not register native application.");

        Volatile.Write(ref _nativeApplicationRegistered, 1);
    }

    private bool HasRegisteredWindows() {
        lock (_gate) {
            return _registrations.Count != 0;
        }
    }

    /// <inheritdoc />
    public void Dispose() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        IInfiniFrameWindow[] windows;
        lock (_gate) {
            windows = _windows.Values.ToArray();
        }

        Exception? windowDisposalFailure = null;
        foreach (IInfiniFrameWindow window in windows) {
            try {
                (window as IDisposable)?.Dispose();
                if (window.LifecycleState != InfiniFrameWindowLifecycleState.Disposed)
                    WaitForWindowTeardown(window);

                if (window.LifecycleState != InfiniFrameWindowLifecycleState.Disposed)
                    throw new InvalidOperationException("A window did not complete native disposal.");

                RemoveTrackedWindow(window);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException) {
                logger.LogWarning(ex, "Failed to dispose an application window");
                windowDisposalFailure ??= ex;
            }
        }

        DrainNaturalWindowTeardowns();
        if (windowDisposalFailure is not null) {
            // The provider's host (and any companion process) must not outlive the application even then.
            if (_hosted is not null) DisposeHostedRuntimeAfterFailure();
            Volatile.Write(ref _disposed, 0);
            throw new InvalidOperationException("The application could not dispose all windows.", windowDisposalFailure);
        }

        lock (_gate) {
            _windows.Clear();
            _registrations.Clear();
        }

        if (_hosted is not null) {
            // Components stop while the host is still alive; the host is shut down and disposed before the services.
            StopRegisteredComponents();
            _hosted.DisposeAsync().AsTask().GetAwaiter().GetResult();
            logger.LogDebug("External host provider disposal completed");
        }
        else {
            ReleaseNativeHandleOrThrow();
            StopRegisteredComponents();
        }
        if (_serviceProvider is IAsyncDisposable asyncServiceProvider)
            asyncServiceProvider.DisposeAsync().AsTask().GetAwaiter().GetResult();
        else (_serviceProvider as IDisposable)?.Dispose();
        _serviceProvider = null;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;

        IInfiniFrameWindow[] windows;
        lock (_gate) {
            windows = _windows.Values.ToArray();
        }

        Exception? windowDisposalFailure = null;
        foreach (IInfiniFrameWindow window in windows) {
            try {
                if (window is IAsyncDisposable asyncDisposable)
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                else (window as IDisposable)?.Dispose();
                if (window.LifecycleState != InfiniFrameWindowLifecycleState.Disposed)
                    throw new InvalidOperationException("A window did not complete native disposal.");

                RemoveTrackedWindow(window);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException) {
                logger.LogWarning(ex, "Failed to asynchronously dispose an application window");
                windowDisposalFailure ??= ex;
            }
        }

        await DrainNaturalWindowTeardownsAsync().ConfigureAwait(false);
        if (windowDisposalFailure is not null) {
            if (_hosted is not null) {
                try { await _hosted.DisposeAsync().ConfigureAwait(false); }
                catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException) {
                    logger.LogWarning(ex, "Failed to dispose the external host provider after a window disposal failure");
                }
            }
            Volatile.Write(ref _disposed, 0);
            throw new InvalidOperationException("The application could not dispose all windows.", windowDisposalFailure);
        }

        lock (_gate) {
            _windows.Clear();
            _registrations.Clear();
        }

        if (_hosted is not null) {
            await StopRegisteredComponentsAsync().ConfigureAwait(false);
            await _hosted.DisposeAsync().ConfigureAwait(false);
        }
        else {
            ReleaseNativeHandleOrThrow();
            await StopRegisteredComponentsAsync().ConfigureAwait(false);
        }
        if (_serviceProvider is IAsyncDisposable asyncServiceProvider)
            await asyncServiceProvider.DisposeAsync().ConfigureAwait(false);
        else (_serviceProvider as IDisposable)?.Dispose();
        _serviceProvider = null;
    }

    internal void RegisterWindowBuilder(string id, InfiniFrameWindowBuilder builder, IServiceProvider? provider = null) {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(builder);
        RegisterWindowCore(id, null, builder, provider);
    }

    private void BeginRun() {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (Interlocked.CompareExchange(ref _runState, 1, 0) != 0)
            throw new InvalidOperationException("The InfiniFrame application can only be run once.");
    }

    internal void ValidateWindowIntegrationTargets(IReadOnlyList<string>? ids, string integrationName) {
        lock (_gate) {
            GetIntegrationTargets(ids, integrationName);
        }
    }

    internal void ApplyWindowIntegration(
        IReadOnlyList<string>? ids,
        string integrationName,
        Action<IInfiniFrameWindowBuilder> configure
    ) {
        ArgumentNullException.ThrowIfNull(configure);
        lock (_gate) {
            foreach (int index in GetIntegrationTargets(ids, integrationName)) {
                (string? id, Action<IInfiniFrameWindowBuilder>? existing, InfiniFrameWindowBuilder? builder, IServiceProvider? provider) = _registrations[index];
                _registrations[index] = (id, target => {
                    existing?.Invoke(target);
                    configure(target);
                }, builder, provider);
            }
        }
    }

    internal void RegisterShutdownAction(Func<Task> action) {
        ArgumentNullException.ThrowIfNull(action);
        lock (_gate) {
            _shutdownActions.Add(action);
        }
    }

    internal void RegisterStartupAction(Func<CancellationToken, Task> action) {
        ArgumentNullException.ThrowIfNull(action);
        lock (_gate) {
            _startupActions.Add(action);
        }
    }

    private void RegisterWindowCore(
        string? id,
        Action<IInfiniFrameWindowBuilder>? configure,
        InfiniFrameWindowBuilder? builder,
        IServiceProvider? provider = null
    ) {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        lock (_gate) {
            if (_built || Volatile.Read(ref _runState) != 0)
                throw new InvalidOperationException("Cannot register windows after the application run has started.");
            if (id is not null && _registrations.Any(registration =>
                    string.Equals(registration.Id, id, StringComparison.Ordinal)))
                throw new ArgumentException($"A window with id '{id}' is already registered.", nameof(id));

            _registrations.Add((id, configure, builder, provider));
        }
    }

    private List<int> GetIntegrationTargets(IReadOnlyList<string>? ids, string integrationName) {
        if (ids is null || ids.Count == 0) {
            if (_registrations.Count == 0)
                throw new InvalidOperationException(
                    $"Cannot bind {integrationName}: no windows are registered. Register a window before configuring the integration.");
            if (_registrations.Count != 1)
                throw new InvalidOperationException(
                    $"Cannot bind {integrationName}: {_registrations.Count} windows are registered. Specify explicit window IDs.");

            return [0];
        }

        if (ids.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException($"{integrationName} window IDs must not be null or whitespace.", nameof(ids));
        if (ids.Count != ids.Distinct(StringComparer.Ordinal).Count())
            throw new ArgumentException($"{integrationName} window IDs must not contain duplicates.", nameof(ids));

        var targets = new List<int>(ids.Count);
        foreach (string id in ids) {
            int index = _registrations.FindIndex(registration => string.Equals(registration.Id, id, StringComparison.Ordinal));
            if (index < 0)
                throw new InvalidOperationException(
                    $"Cannot bind {integrationName}: no registered window has ID '{id}'.");

            targets.Add(index);
        }

        return targets;
    }

    private void BuildAllWindows() {
        (string Id, IInfiniFrameWindow Window)[] built = [];
        Exception? buildFailure = null;
        var windows = new List<(string Id, IInfiniFrameWindow Window)>();
        lock (_gate) {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            if (_built) return;

            try {
                foreach ((string? id, Action<IInfiniFrameWindowBuilder>? configure, InfiniFrameWindowBuilder? registeredBuilder, IServiceProvider? provider) in _registrations) {
                    InfiniFrameWindowBuilder builder = registeredBuilder ?? new InfiniFrameWindowBuilder();
                    configure?.Invoke(builder);
                    string windowId = id ?? Guid.NewGuid().ToString("N");
                    if (_hosted is not null) {
                        // Validated and mapped only; the provider is asked for native windows after registration.
                        windows.Add((windowId, InfiniFrameHostedWindow.Create(_hosted, builder, provider ?? RootServiceProvider)));
                        continue;
                    }
                    builder.SetApplicationHandle(_nativeHandle.DangerousGetHandle());
                    windows.Add((windowId, builder.Build(provider ?? _serviceProvider)));
                }

                foreach ((string id, IInfiniFrameWindow window) in windows) {
                    _windows.Add(id, window);
                }

                _registrations.Clear();
                _built = true;
                built = [.. windows];
            }
            catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException) {
                buildFailure = exception;
            }
        }

        if (buildFailure is not null) {
            Exception? cleanupFailure = null;
            if (windows.Count > 0) {
                try {
                    // Keep the native platform alive long enough to finish teardown.
                    // AppKit's shutdown queues closes onto the main run loop; Windows
                    // needs its message pump; GTK can synchronously destroy on its owner.
                    Shutdown();
                    if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsLinux()) {
                        foreach ((_, IInfiniFrameWindow window) in windows)
                            window.Close();
                    }

                    if (OperatingSystem.IsLinux()) {
                        foreach ((_, IInfiniFrameWindow window) in windows)
                            (window as IDisposable)?.Dispose();
                    }

                    RunNativeLoop();
                }
                catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException) {
                    cleanupFailure = exception;
                    logger.LogWarning(exception, "Failed to drain native startup after a window build failure");
                }
            }

            foreach ((_, IInfiniFrameWindow window) in windows) {
                try {
                    (window as IDisposable)?.Dispose();
                    if (window.LifecycleState != InfiniFrameWindowLifecycleState.Disposed)
                        WaitForWindowTeardown(window);
                    if (window.LifecycleState != InfiniFrameWindowLifecycleState.Disposed)
                        throw new InvalidOperationException("A partially built window did not complete native disposal.");
                }
                catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException) {
                    cleanupFailure ??= exception;
                    logger.LogWarning(exception, "Failed to clean up a window after application startup failed");
                }
            }

            if (cleanupFailure is not null)
                throw new AggregateException("Application window construction and partial-window cleanup both failed.", buildFailure, cleanupFailure);

            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(buildFailure).Throw();
        }

        foreach ((_, IInfiniFrameWindow window) in built) {
            WindowCreated?.Invoke(window);
        }

        foreach ((string id, IInfiniFrameWindow window) in built) {
            lock (_gate) {
                _naturalWindowTeardowns.Add(TrackNaturalWindowCloseAsync(id, window));
            }
        }
    }

    private async Task TrackNaturalWindowCloseAsync(string id, IInfiniFrameWindow window) {
        try {
            await window.Features.Lifecycle.WaitForTeardownAsync().ConfigureAwait(false);
            if (window is IAsyncDisposable asyncDisposable)
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            else (window as IDisposable)?.Dispose();
            RemoveTrackedWindow(id, window);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException and not StackOverflowException) {
            logger.LogDebug(exception, "Could not finalize a naturally closed application window");
        }
    }

    private void RemoveTrackedWindow(IInfiniFrameWindow window) {
        string? id;
        lock (_gate) {
            id = _windows.FirstOrDefault(pair => ReferenceEquals(pair.Value, window)).Key;
            if (id is null) return;

            _windows.Remove(id);
        }

        WindowDestroyed?.Invoke(window);
    }

    private void RemoveTrackedWindow(string id, IInfiniFrameWindow window) {
        lock (_gate) {
            if (!_windows.TryGetValue(id, out IInfiniFrameWindow? tracked) || !ReferenceEquals(tracked, window)) return;

            _windows.Remove(id);
        }

        WindowDestroyed?.Invoke(window);
    }

    private void DrainNaturalWindowTeardowns() {
        Task[] teardowns;
        lock (_gate) {
            teardowns = _naturalWindowTeardowns.ToArray();
            _naturalWindowTeardowns.Clear();
        }

        foreach (Task teardown in teardowns) teardown.GetAwaiter().GetResult();
    }

    /// <summary>
    ///     Gives a window whose native teardown milestone is still pending a bounded window to complete.
    /// </summary>
    /// <remarks>
    ///     The native teardown milestone is delivered through the platform run loop and completes
    ///     asynchronously. A synchronous application disposal can otherwise observe the window before
    ///     that completion lands and report a failed native disposal for a window that is in fact
    ///     tearing down correctly.
    /// </remarks>
    private static void WaitForWindowTeardown(IInfiniFrameWindow window) {
        try {
            window.Features.Lifecycle.WaitForTeardownAsync()
                .AsTask()
                .WaitAsync(TimeSpan.FromSeconds(5))
                .GetAwaiter()
                .GetResult();
        }
        catch (TimeoutException) {
            // The teardown milestone was not delivered. The disposal check reports the failure.
        }
        catch (Exception exception) when (ExceptionsUtility.IsNonFatalException(exception)) {
            // The teardown milestone could not be observed. The disposal check reports the failure.
        }
    }

    private async Task DrainNaturalWindowTeardownsAsync() {
        Task[] teardowns;
        lock (_gate) {
            teardowns = _naturalWindowTeardowns.ToArray();
            _naturalWindowTeardowns.Clear();
        }

        await Task.WhenAll(teardowns).ConfigureAwait(false);
    }

    private void EnsureBuilt() {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (!_built) throw new InvalidOperationException("Windows have not been built yet. Call Run() or RunAsync() first.");
    }

    private void RunNativeLoop() {
        if (OperatingSystem.IsWindows()) {
            InfiniFrameNativeInteropStatus status = InfiniFrameNative.ApplicationRun(_nativeHandle.DangerousGetHandle());
            if (status != InfiniFrameNativeInteropStatus.Success)
                throw new InfiniFrameNativeInteropException(
                    InfiniFrameNative.GetLastErrorMessage() ?? "Could not run the native application.");

            return;
        }

        InfiniFrameNativeInteropStatus linuxStatus = InfiniFrameNative.ApplicationRun(_nativeHandle.DangerousGetHandle());
        if (linuxStatus != InfiniFrameNativeInteropStatus.Success)
            throw new InfiniFrameNativeInteropException(
                InfiniFrameNative.GetLastErrorMessage() ?? "Could not run the native application.");
    }

    /// <summary>
    ///     Run sequence for an external host provider, mirroring the default one: start the host (instead of registering
    ///     the native application), start components, build and register the window facades, ask the provider for the
    ///     native windows, then wait for the windows, a shutdown request or the host to finish. Disposal follows in the caller.
    /// </summary>
    private async Task RunHostedAsync(InfiniFrameHostedRuntime hosted, CancellationToken cancellationToken) {
        if (!HasRegisteredWindows()) return;
        await hosted.StartAsync(RootServiceProvider, cancellationToken).ConfigureAwait(false);
        if (IsShutdownRequested) return;
        await StartRegisteredComponentsAsync().ConfigureAwait(false);
        BuildAllWindows();
        InfiniFrameHostedWindow[] windows = [.. Windows.OfType<InfiniFrameHostedWindow>()];
        await InfiniFrameHostedRuntime.CreateWindowsAsync(windows, cancellationToken).ConfigureAwait(false);
        if (IsShutdownRequested) CloseAll();
        Exception? fault = await hosted.WaitForRunCompletionAsync(windows).ConfigureAwait(false);
        if (fault is not null)
            throw new InfiniFrameHostOperationException($"The external host provider '{hosted.DisplayName}' failed.", fault);
    }

    private void DisposeHostedRuntimeAfterFailure() {
        try { _hosted!.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException) {
            logger.LogWarning(ex, "Failed to dispose the external host provider after a window disposal failure");
        }
    }

    private static void EnsureWindowsStaThread() {
        if (OperatingSystem.IsWindows() && Thread.CurrentThread.GetApartmentState() != ApartmentState.STA)
            throw new InvalidOperationException("InfiniFrameApplication.Run() must be called from a Windows STA thread.");
    }

    internal void AttachServiceProvider(IServiceProvider serviceProvider) => _serviceProvider = serviceProvider;
    internal IServiceProvider RootServiceProvider => _serviceProvider
        ?? throw new InvalidOperationException("The application service provider has not been initialized.");

    private void StopRegisteredComponents() {
        Func<Task>[] actions;
        lock (_gate) {
            actions = _shutdownActions.ToArray();
            _shutdownActions.Clear();
        }

        foreach (Func<Task> action in actions) {
            try { action().GetAwaiter().GetResult(); }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException) {
                logger.LogWarning(ex, "Failed to stop an application component");
            }
        }
    }

    private void StartRegisteredComponents() {
        Func<CancellationToken, Task>[] actions;
        lock (_gate) {
            actions = _startupActions.ToArray();
        }

        foreach (Func<CancellationToken, Task> action in actions)
            action(CancellationToken.None).GetAwaiter().GetResult();
    }

    private async Task StartRegisteredComponentsAsync(CancellationToken ct) {
        Func<CancellationToken, Task>[] actions;
        lock (_gate) {
            actions = _startupActions.ToArray();
        }

        foreach (Func<CancellationToken, Task> action in actions)
            await action(ct).ConfigureAwait(false);
    }

    private async Task StopRegisteredComponentsAsync() {
        Func<Task>[] actions;
        lock (_gate) {
            actions = _shutdownActions.ToArray();
            _shutdownActions.Clear();
        }

        foreach (Func<Task> action in actions) {
            try { await action().ConfigureAwait(false); }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException) {
                logger.LogWarning(ex, "Failed to stop an application component");
            }
        }
    }

    internal void ApplyWindowIntegrationToAll(
        Action<IInfiniFrameWindowBuilder> configure
    ) {
        ArgumentNullException.ThrowIfNull(configure);
        lock (_gate) {
            for (int index = 0; index < _registrations.Count; index++) {
                (string? id, Action<IInfiniFrameWindowBuilder>? existing, InfiniFrameWindowBuilder? builder, IServiceProvider? provider) = _registrations[index];
                _registrations[index] = (id, target => {
                    existing?.Invoke(target);
                    configure(target);
                }, builder, provider);
            }
        }
    }

    private void EnsureNativeHandleReleased() {
        if (_nativeHandle.ReleaseStatus == InfiniFrameNativeInteropStatus.Success) return;

        _ = InfiniFrameNative.ApplicationGetWindowCount(_nativeHandle.DangerousGetHandle(), out nuint nativeWindowCount);
        throw new InfiniFrameNativeInteropException(
            $"Could not destroy the native application ({_nativeHandle.ReleaseStatus}); " +
            $"managed windows remaining: {Windows.Count}, native windows remaining: {nativeWindowCount}. " +
            (InfiniFrameNative.GetLastErrorMessage() ?? "No native error message provided."));
    }

    private void ReleaseNativeHandleOrThrow() {
        if (_nativeHandle.TryRelease()) return;

        Volatile.Write(ref _disposed, 0);
        EnsureNativeHandleReleased();
    }
}
