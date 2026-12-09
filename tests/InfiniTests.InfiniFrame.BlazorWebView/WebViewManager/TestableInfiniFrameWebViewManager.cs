// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame.BlazorWebView;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace InfiniTests.InfiniFrame.BlazorWebView.WebViewManager;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class TestableInfiniFrameWebViewManager(
    IServiceProvider provider,
    Dispatcher dispatcher,
    IFileProvider fileProvider,
    JSComponentConfigurationStore jsComponents,
    IOptions<InfiniFrameBlazorAppConfiguration> config,
    // ReSharper disable once ContextualLoggerProblem
    ILogger<InfiniFrameWebViewManager> logger
) : InfiniFrameWebViewManager(provider, dispatcher, fileProvider, jsComponents, config, logger) {
    internal void SendMessageForTest(string message) => SendMessage(message);
}
