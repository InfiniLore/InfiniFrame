// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
namespace InfiniTests.TestingPlatform.MacOs;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class MainQueueSendState(
    SendOrPostCallback callback,
    object? state,
    ManualResetEventSlim completed
) {
    internal SendOrPostCallback Callback { get; } = callback;
    internal object? State { get; } = state;
    internal ManualResetEventSlim Completed { get; } = completed;
    internal Exception? Exception { get; set; }
}
