// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using Microsoft.AspNetCore.Components;

namespace InfiniTests.InfiniFrame.BlazorWebView.RootComponents.TestComponents;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class OtherComponent : IComponent {
    public void Attach(RenderHandle renderHandle) { }
    public Task SetParametersAsync(ParameterView parameters) => Task.CompletedTask;
}
