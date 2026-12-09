// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;

namespace InfiniAutomationTests.BlazorWebView.MudBlazor.TestUtility;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public sealed record WindowTestState(string Title, bool IsFullScreen) {
    public static WindowTestState Default { get; } = new(
        "InfiniFrame Playwright BlazorWebView",
        false
    );

    public void Restore(IInfiniFrameWindow window) {
        window.Features.State.SetFullScreen(IsFullScreen);
        window.Features.Decorations.SetTitle(Title);
    }
}
