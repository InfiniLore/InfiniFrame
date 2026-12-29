// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniTests;
using TUnit.Core;
using TUnit.Core.Executors;
using InfiniTests.TestingPlatform.MacOs;

// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[assembly: DefaultTimeout]
[assembly: Retry(3)]
[assembly: TestExecutor<MacOsMainThreadExecutor>]

public static class TestSessionDiagnostics {
    [After(TestSession)]
    public static void LogUnobservedTaskExceptions(TestSessionContext context) {
        foreach (Exception exception in context.UnobservedTaskExceptions)
            Console.Error.WriteLine($"[Window test session unobserved task] {exception}");
    }
}
