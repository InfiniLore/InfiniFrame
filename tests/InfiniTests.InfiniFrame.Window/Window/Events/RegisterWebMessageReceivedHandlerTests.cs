// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using InfiniFrame;
using InfiniFrame.Window.Builder;
using InfiniFrame.Window.Events;
using InfiniTests.InfiniFrame.Window.Events.TestHelpers;

namespace InfiniTests.InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class RegisterWebMessageReceivedHandlerTests {
    [Test]
    public async Task AtBuilderStage_HandlerWithService_ResolvesServiceFromWindowServiceProvider(CancellationToken ct = default) {
        // Arrange
        var eventsStore = new InfiniFrameEventsStore();
        var builder = InfiniFrameWindowBuilder.Create(events: eventsStore);
        var service = new TestService();
        Mock<IInfiniFrameWindow> window = MockFactory.CreateWindowMock();
        window.ServiceProvider.Returns(new TestServiceProvider(service));

        var tcs = new TaskCompletionSource<(string ServiceId, string Message)>();
        builder.RegisterWebMessageReceivedHandler((IInfiniFrameWindow _, string message, TestService resolvedService) => {
            tcs.TrySetResult((resolvedService.Id, message));
        });

        // Act
        eventsStore.WebMessageReceived.Invoke(window.Object, new InfiniFrameWebMessageReceivedEvent("ping", null));

        // Assert
        (string ServiceId, string Message) result = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(1));
        await Assert.That(result.ServiceId).IsEqualTo(service.Id);
        await Assert.That(result.Message).IsEqualTo("ping");
    }

    [Test]
    public async Task AtBuilderStage_HandlerWithOrigin_ReceivesOriginFromEventPayload(CancellationToken ct = default) {
        // Arrange
        var eventsStore = new InfiniFrameEventsStore();
        var builder = InfiniFrameWindowBuilder.Create(events: eventsStore);
        Mock<IInfiniFrameWindow> window = MockFactory.CreateWindowMock();

        var tcs = new TaskCompletionSource<string?>();
        builder.RegisterWebMessageReceivedHandler((_, _, origin) => tcs.TrySetResult(origin));

        // Act
        eventsStore.WebMessageReceived.Invoke(window.Object, new InfiniFrameWebMessageReceivedEvent("ping", "https://example.test"));

        // Assert
        string? origin = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(1));
        await Assert.That(origin).IsEqualTo("https://example.test");
    }

}
