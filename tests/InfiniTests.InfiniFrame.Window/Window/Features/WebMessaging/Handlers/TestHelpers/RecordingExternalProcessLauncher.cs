// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Diagnostics;
using InfiniFrame.Window.Interop;

namespace InfiniTests.InfiniFrame.Window.Features.WebMessaging.Handlers.TestHelpers;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Test double that records calls instead of opening a real browser.</summary>
internal sealed class RecordingExternalProcessLauncher : IExternalProcessLauncher {
    public int CallCount { get; private set; }
    public ProcessStartInfo? LastStartInfo { get; private set; }

    public Process? Start(ProcessStartInfo startInfo) {
        CallCount++;
        LastStartInfo = startInfo;
        return null;
    }
}
