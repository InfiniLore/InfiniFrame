// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;

namespace InfiniAutomationTests.BlazorWebView.MudBlazor.TestUtility;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public sealed class WindowTestStateResetCoordinator {
    public event Func<Task>? Resetting;

    public async Task RestoreAsync(IInfiniFrameWindow window) {
        if (window.Features.Lifecycle.IsClosedOrClosing()) return;

        WindowTestState.Default.Restore(window);

        if (Resetting is null) return;

        foreach (Func<Task> reset in Resetting.GetInvocationList().Cast<Func<Task>>()) {
            await reset();
        }
    }
}
