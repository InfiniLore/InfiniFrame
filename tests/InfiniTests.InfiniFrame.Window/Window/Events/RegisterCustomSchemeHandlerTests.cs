// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;
using System.Text.Json;
using InfiniFrame;
using InfiniFrame.NativeBridge.Parameters.Window;
using InfiniFrame.Window.Builder;
using InfiniFrame.Window.Events;
using Microsoft.Extensions.Logging.Abstractions;

namespace InfiniTests.InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class RegisterCustomSchemeHandlerTests {
    private static (Stream? Data, string? ContentType) EmptyHandler(IInfiniFrameWindow window, string path) => default;

    [Test]
    public async Task AtBuilderStage_RegistersSchemeInEventsStoreAndNativeParameters(CancellationToken ct = default) {
        // Arrange
        var builder = InfiniFrameWindowBuilder.Create();

        // Act
        builder.RegisterCustomSchemeHandler("app", EmptyHandler);
        InfiniFrameNativeWindowParameters nativeParameters = builder.CollectNativeParameters();
        var events = new InfiniFrameEvents(builder.EventsStore, NullLogger<InfiniFrameEvents>.Instance);
        events.AssignToNativeParameters(ref nativeParameters);

        // Assert
        await Assert.That(builder.EventsStore.CustomScheme.ContainsKey("app")).IsTrue();
        bool foundInNativeParameters = nativeParameters.CustomSchemeNames
            .Where(ptr => ptr != IntPtr.Zero)
            .Any(ptr => string.Equals(Marshal.PtrToStringAnsi(ptr), "app", StringComparison.Ordinal));
        await Assert.That(foundInNativeParameters).IsTrue();
    }

    [Test]
    public async Task AtBuilderStage_CustomSchemeSecurityOptionsAreSerializedWithoutImplicitSecurity(CancellationToken ct = default) {
        // Arrange
        var builder = InfiniFrameWindowBuilder.Create();
        builder.RegisterCustomSchemeHandler(
            "remote-assets",
            new CustomSchemeOptions {
                HasAuthorityComponent = true,
                TreatAsSecure = true,
                EnableCors = true,
                AllowedOrigins = ["https://trusted.example"]
            },
            (_, _) => new CustomSchemeResponse()
        );
        builder.RegisterCustomSchemeHandler("private-assets", EmptyHandler);
        builder.RegisterCustomSchemeHandler("app", EmptyHandler);
        InfiniFrameNativeWindowParameters nativeParameters = builder.CollectNativeParameters();
        var events = new InfiniFrameEvents(builder.EventsStore, NullLogger<InfiniFrameEvents>.Instance);
        events.AssignToNativeParameters(ref nativeParameters);

        // Act
        using JsonDocument options = JsonDocument.Parse(nativeParameters.CustomSchemeRegistrationOptionsJson!);
        JsonElement remote = options.RootElement.GetProperty("remote-assets");
        JsonElement privateScheme = options.RootElement.GetProperty("private-assets");
        JsonElement app = options.RootElement.GetProperty("app");

        // Assert
        await Assert.That(remote.GetProperty("HasAuthorityComponent").GetBoolean()).IsTrue();
        await Assert.That(remote.GetProperty("TreatAsSecure").GetBoolean()).IsTrue();
        await Assert.That(remote.GetProperty("EnableCors").GetBoolean()).IsTrue();
        await Assert.That(remote.GetProperty("AllowedOrigins")[0].GetString()).IsEqualTo("https://trusted.example");
        await Assert.That(privateScheme.GetProperty("HasAuthorityComponent").GetBoolean()).IsFalse();
        await Assert.That(privateScheme.GetProperty("TreatAsSecure").GetBoolean()).IsFalse();
        await Assert.That(privateScheme.GetProperty("EnableCors").GetBoolean()).IsFalse();
        await Assert.That(app.GetProperty("HasAuthorityComponent").GetBoolean()).IsTrue();
        await Assert.That(app.GetProperty("TreatAsSecure").GetBoolean()).IsTrue();
    }

    [Test]
    public async Task AtBuilderStage_ReRegisteringSameScheme_DoesNotDuplicateNativeParameterEntries(CancellationToken ct = default) {
        // Arrange
        var builder = InfiniFrameWindowBuilder.Create();

        // Act
        for (int i = 0; i < 100; i++) {
            builder.RegisterCustomSchemeHandler("app", EmptyHandler);
        }

        InfiniFrameNativeWindowParameters nativeParameters = builder.CollectNativeParameters();
        var events = new InfiniFrameEvents(builder.EventsStore, NullLogger<InfiniFrameEvents>.Instance);
        events.AssignToNativeParameters(ref nativeParameters);

        // Assert
        int appEntries = nativeParameters.CustomSchemeNames
            .Where(ptr => ptr != IntPtr.Zero)
            .Count(ptr => string.Equals(Marshal.PtrToStringAnsi(ptr), "app", StringComparison.Ordinal));
        await Assert.That(appEntries).IsEqualTo(1);
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task AtWindowStage_DirectAssignment_RegistersSchemeInEventsStore(CancellationToken ct = default) {
        // Arrange
        using var windowUtility = InfiniFrameTestWindow.Create(ct);
        IInfiniFrameWindow window = windowUtility.Window;

        // Act
        window.RegisterCustomSchemeHandler("app", EmptyHandler);

        // Assert
        await Assert.That(window.EventsStore.CustomScheme.ContainsKey("app")).IsTrue();
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task AtWindowStage_ThroughBuilderAssignment_RegistersSchemeInEventsStore(CancellationToken ct = default) {
        // Arrange
        using var windowUtility = InfiniFrameTestWindow.Create(builder: builder => {
            builder.RegisterCustomSchemeHandler("app", EmptyHandler);
        }, ct);
        IInfiniFrameWindow window = windowUtility.Window;
        // Act
        IInfiniFrameWindowBuilder builder = windowUtility.BuilderSnapshot;

        // Assert
        await Assert.That(builder.EventsStore.CustomScheme.ContainsKey("app")).IsTrue();
        await Assert.That(window.EventsStore.CustomScheme.ContainsKey("app")).IsTrue();
    }

    [Test]
    [OnlyRunOnMacOs]
    [NotInParallelInfiniTests]
    public async Task OnMacOs_PooledSession_DoesNotReusePriorCustomSchemeRegistration(CancellationToken ct = default) {
        // Arrange & Act
        using (var first = InfiniFrameTestWindow.Create(builder: builder => {
            builder.RegisterCustomSchemeHandler("first-session", EmptyHandler);
            }, ct)) {
            first.Window.Close();
            await first.Window.WaitForCloseAsync(ct);
        }

        using var second = InfiniFrameTestWindow.Create(builder: builder => {
            builder.RegisterCustomSchemeHandler("second-session", EmptyHandler);
        }, ct);
        // Assert
        await Assert.That(second.Window.EventsStore.CustomScheme.ContainsKey("second-session")).IsTrue();
        await Assert.That(second.Window.EventsStore.CustomScheme.ContainsKey("first-session")).IsFalse();
    }

    [Test]
    [OnlyRunOnMacOs]
    [NotInParallelInfiniTests]
    [DefaultTimeout(15_000)]
    public async Task OnMacOs_PooledHost_RoutesNativeSchemeRequestOnlyToCurrentSession(CancellationToken ct = default) {
        // Arrange & Act
        int firstCalls = 0;
        int secondCalls = 0;
        using (var first = InfiniFrameTestWindow.Create(builder: builder => {
                builder.RegisterCustomSchemeHandler("pooltest", handler: (_, _) => {
                    Interlocked.Increment(ref firstCalls);
                    return default;
                });
                builder.Features.PageNavigation.SetStartPageContent("<img src='pooltest://first/resource'>");
            }, ct)) {
            await WaitForAsync(condition: () => Volatile.Read(ref firstCalls) > 0, ct);
            first.Window.Close();
            await first.Window.WaitForCloseAsync(ct);
        }

        using var second = InfiniFrameTestWindow.Create(builder: builder => {
            builder.RegisterCustomSchemeHandler("pooltest", handler: (_, _) => {
                Interlocked.Increment(ref secondCalls);
                return default;
            });
            builder.Features.PageNavigation.SetStartPageContent("<img src='pooltest://second/resource'>");
        }, ct);
        await WaitForAsync(condition: () => Volatile.Read(ref secondCalls) > 0, ct);
        // Assert
        await Assert.That(firstCalls).IsEqualTo(1);
    }

    private static async Task WaitForAsync(Func<bool> condition, CancellationToken ct) {
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (!condition()) {
            if (DateTime.UtcNow >= deadline) throw new TimeoutException("Expected custom-scheme request was not received.");

            await Task.Delay(25, ct);
        }
    }
}
