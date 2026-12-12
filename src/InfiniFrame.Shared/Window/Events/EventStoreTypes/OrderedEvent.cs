// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Collections.Immutable;

namespace InfiniFrame;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>
///     Represents an ordered collection of handlers that are invoked in sequence.
/// </summary>
public sealed record OrderedEvent {
    private ImmutableArray<Action<IInfiniFrameWindow>> _handlers = ImmutableArray<Action<IInfiniFrameWindow>>.Empty;
    /// <summary>
    ///     Gets a snapshot of the current handler registrations.
    /// </summary>
    public ImmutableArray<Action<IInfiniFrameWindow>> Snapshot => _handlers;

    // -----------------------------------------------------------------------------------------------------------------
    // Methods
    // -----------------------------------------------------------------------------------------------------------------
    /// <summary>
    ///     Adds a handler to the end of the invocation list.
    /// </summary>
    /// <param name="handler">The handler to add.</param>
    public void Add(Action<IInfiniFrameWindow> handler) {
        ArgumentNullException.ThrowIfNull(handler);
        ImmutableInterlocked.Update(
            ref _handlers,
            transformer: static (current, item) => current.Add(item),
            handler
        );
    }

    /// <summary>
    ///     Removes a handler from the invocation list.
    /// </summary>
    /// <param name="handler">The handler to remove.</param>
    public void Remove(Action<IInfiniFrameWindow> handler) {
        ArgumentNullException.ThrowIfNull(handler);
        ImmutableInterlocked.Update(
            ref _handlers,
            transformer: static (current, item) => current.Remove(item),
            handler
        );
    }

    /// <summary>
    ///     Invokes all registered handlers in registration order.
    /// </summary>
    /// <param name="window">The window instance to pass to each handler.</param>
    /// <remarks>Handler exceptions are propagated to the caller.</remarks>
    public void Invoke(IInfiniFrameWindow window) {
        foreach (Action<IInfiniFrameWindow> handler in _handlers) {
            handler(window);
        }
    }
}
