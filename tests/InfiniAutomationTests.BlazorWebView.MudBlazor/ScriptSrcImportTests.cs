// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text.Json;
using InfiniAutomationTests.BlazorWebView.MudBlazor.TestUtility;
using InfiniAutomationTests.Tests;
using InfiniTests;
using Microsoft.Playwright;

namespace InfiniAutomationTests.BlazorWebView.MudBlazor;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
// ReSharper disable once UnusedType.Global
public sealed class ScriptSrcImportTests : InfiniFramePlaywrightTestBase {
    protected override IPlaywrightRuntimeContext RuntimeContext => PlaywrightContext.Instance;

    [Test]
    [NotInParallelInfiniAutomationTests]
    public async Task ClassicScriptSrc_IsLoaded_AndExecutesCode(CancellationToken ct = default) {
        // Arrange & Act
        IPage page = await GetRootPageAsync();

        var state = await EvaluateWhenPageReadyAsync<JsonElement>(
            page,
            // lang=javascript
            """
            () => ({
                loaded: window.__scriptSrcSmokeLoaded === true,
                runCount: window.__scriptSrcSmokeRunCount ?? 0,
                hasEchoFunction: typeof window.scriptSrcSmokeEcho === "function",
                echoResult: typeof window.scriptSrcSmokeEcho === "function"
                    ? window.scriptSrcSmokeEcho("ok")
                    : null
            })
            """
        );

        // Assert
        await Assert.That(state.GetProperty("loaded").GetBoolean()).IsTrue();
        await Assert.That(state.GetProperty("runCount").GetInt32()).IsGreaterThan(0);
        await Assert.That(state.GetProperty("hasEchoFunction").GetBoolean()).IsTrue();
        await Assert.That(state.GetProperty("echoResult").GetString()).IsEqualTo("script-src-smoke:ok");
    }
}
