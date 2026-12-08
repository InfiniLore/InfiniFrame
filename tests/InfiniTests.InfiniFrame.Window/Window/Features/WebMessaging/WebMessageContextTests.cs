// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Text.Json;
using InfiniFrame.Js.Interop;
using InfiniFrame.NativeBridge.Parameters.Window;
using InfiniFrame.Window.Events;
using InfiniTests.Substitutes;
using Microsoft.Extensions.Logging.Abstractions;

namespace InfiniTests.InfiniFrame.Window.Features.WebMessaging;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class WebMessageContextTests {
    private const string TestMessageCommand = nameof(TestMessageCommand);

    // -----------------------------------------------------------------------------------------------------------------
    // Test Methods
    // -----------------------------------------------------------------------------------------------------------------
    [Test]
    public async Task OnWebMessageReceived_WithOrigin_PublishesOriginViaEventPayload(CancellationToken ct = default) {
        // Arrange
        var eventsStore = new InfiniFrameEventsStore();
        var events = new InfiniFrameEvents(eventsStore, NullLogger<InfiniFrameEvents>.Instance);
        var window = new RecordingInfiniFrameWindowSubstitute();
        var nativeParameters = default(InfiniFrameNativeWindowParameters);
        events.AssignToNativeParameters(ref nativeParameters);
        events.AssignToWindow(window.Window);

        string? observedMessage = null;
        eventsStore.WebMessagePostData.Add(TestMessageCommand, handler: (_, message) => {
            observedMessage = message;
        });

        // Act
        events.OnWebMessageReceived(CreatePostEnvelope(TestMessageCommand, "TEST"), "https://webview.example");

        // Assert
        await Assert.That(observedMessage).IsNotNull();
    }

    [Test]
    public async Task OnWebMessageReceived_WithBlazorWebViewMessage_PublishesRawMessage(CancellationToken ct = default) {
        // Arrange
        var eventsStore = new InfiniFrameEventsStore();
        var events = new InfiniFrameEvents(eventsStore, NullLogger<InfiniFrameEvents>.Instance);
        var window = new RecordingInfiniFrameWindowSubstitute();
        var nativeParameters = default(InfiniFrameNativeWindowParameters);
        events.AssignToNativeParameters(ref nativeParameters);
        events.AssignToWindow(window.Window);

        string? observedMessage = null;
        string? observedOrigin = null;
        eventsStore.WebMessageReceived.Add((_, payload) => {
            observedMessage = payload.Message;
            observedOrigin = payload.Origin;
        });

        const string blazorWebViewMessage = "__bwv:[\"AttachPage\",\"app://localhost/\",\"app://localhost/\"]";

        // Act
        events.OnWebMessageReceived(blazorWebViewMessage, "app://localhost/");

        // Assert
        await Assert.That(observedMessage).IsEqualTo(blazorWebViewMessage);
        await Assert.That(observedOrigin).IsEqualTo("app://localhost/");
    }

    [Test]
    public async Task OnWebMessageReceived_RejectsRawMalformedUnsupportedAndOversizedMessages(CancellationToken ct = default) {
        // Arrange
        var eventsStore = new InfiniFrameEventsStore();
        var events = new InfiniFrameEvents(eventsStore, NullLogger<InfiniFrameEvents>.Instance);
        var window = new RecordingInfiniFrameWindowSubstitute();
        var nativeParameters = default(InfiniFrameNativeWindowParameters);
        events.AssignToNativeParameters(ref nativeParameters);
        events.AssignToWindow(window.Window);

        int postHandlerInvocations = 0;
        int passThroughInvocations = 0;
        eventsStore.WebMessagePostData.Add("example", handler: (_, _) => postHandlerInvocations++);
        eventsStore.WebMessageReceived.Add((_, _) => passThroughInvocations++);

        string[] invalidMessages = [
            "text",
            "{broken",
            """{"id":"example","command":"Post","version":1,"data":"text"}""",
            new('x', InteropEnvelopeProtocol.MaxMessageSizeBytes + 1)
        ];

        // Act
        foreach (string message in invalidMessages)
            events.OnWebMessageReceived(message);

        // Assert
        await Assert.That(postHandlerInvocations).IsEqualTo(0);
        await Assert.That(passThroughInvocations).IsEqualTo(0);
    }

    private static string CreatePostEnvelope(string id, string? data = null)
        => JsonSerializer.Serialize(new {
            id,
            command = "Post",
            version = 2,
            data
        });
}
