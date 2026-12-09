// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Reflection;
using System.Runtime.InteropServices;
using InfiniFrame;
using InfiniFrame.NativeBridge.Delegates;
using InfiniFrame.Window.Events;
using Microsoft.Extensions.Logging.Abstractions;

namespace InfiniTests.InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
[NotInParallelInfiniTests]
public class CustomSchemeRequestPipelineTests {
    [Test]
    public async Task Callback_ExposesRequestAndEmitsConfiguredResponse(CancellationToken ct = default) {
        // Arrange
        CustomSchemeRequest? receivedRequest = null;
        byte[] receivedBody = [];
        var store = new InfiniFrameEventsStore();
        store.CustomSchemeRegistrationOptions.Add("asset", new CustomSchemeOptions {
            EnableCors = true,
            AllowedOrigins = ["https://trusted.example"]
        });
        store.CustomSchemeRequestHandlers.Add("asset", (_, request) => {
            receivedRequest = request;
            using var body = new MemoryStream();
            request.Body?.CopyTo(body);
            receivedBody = body.ToArray();
            return new CustomSchemeResponse {
                StatusCode = 201,
                ReasonPhrase = "Created",
                Headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
                    ["Content-Type"] = ["application/json"],
                    ["X-Request-Id"] = ["abc-123"]
                },
                Body = new MemoryStream([.. "{\"ok\":true}"u8])
            };
        });
        var events = new InfiniFrameEvents(store, NullLogger<InfiniFrameEvents>.Instance);
        Mock<IInfiniFrameWindow> window = MockFactory.CreateWindowMock();
        window.Id.Returns(Guid.NewGuid());
        events.AssignToWindow(window.Object);

        const string requestUri = "asset://localhost/items";
        const string method = "POST";
        const string origin = "https://trusted.example";
        byte[] bodyBytes = [1, 2, 3];
        IntPtr uriPointer = Marshal.StringToCoTaskMemUTF8(requestUri);
        IntPtr methodPointer = Marshal.StringToCoTaskMemUTF8(method);
        IntPtr originNamePointer = Marshal.StringToCoTaskMemUTF8("Origin");
        IntPtr originValuePointer = Marshal.StringToCoTaskMemUTF8(origin);
        IntPtr headerPointer = Marshal.AllocCoTaskMem(Marshal.SizeOf<CustomSchemeHeaderDescriptor>());
        IntPtr bodyPointer = Marshal.AllocCoTaskMem(bodyBytes.Length);
        Marshal.StructureToPtr(new CustomSchemeHeaderDescriptor {
            NameUtf8 = originNamePointer,
            ValueUtf8 = originValuePointer
        }, headerPointer, fDeleteOld: false);
        Marshal.Copy(bodyBytes, 0, bodyPointer, bodyBytes.Length);
        var requestDescriptor = new CustomSchemeRequestDescriptor {
            StructSize = (uint)Marshal.SizeOf<CustomSchemeRequestDescriptor>(),
            AbiVersion = CustomSchemeRequestDescriptor.CurrentAbiVersion,
            UriUtf8 = uriPointer,
            MethodUtf8 = methodPointer,
            Headers = headerPointer,
            HeaderCount = 1,
            Body = bodyPointer,
            BodyLength = (ulong)bodyBytes.Length
        };
        object?[] callbackArguments = [requestDescriptor, new CustomSchemeResponseDescriptor()];
        MethodInfo callback = typeof(InfiniFrameEvents).GetMethod(
            "OnCustomSchemeNative",
            BindingFlags.Instance | BindingFlags.NonPublic
        )!;

        // Act
        int handled = (int)callback.Invoke(events, callbackArguments)!;
        var response = (CustomSchemeResponseDescriptor)callbackArguments[1]!;
        try {
            // Assert
            await Assert.That(handled).IsEqualTo(1);
            await Assert.That(receivedRequest).IsNotNull();
            await Assert.That(receivedRequest!.Scheme).IsEqualTo("asset");
            await Assert.That(receivedRequest.Uri).IsEqualTo(requestUri);
            await Assert.That(receivedRequest.Method).IsEqualTo(method);
            await Assert.That(receivedRequest.Headers["Origin"]).IsEquivalentTo([origin]);
            await Assert.That(receivedBody).IsEquivalentTo(bodyBytes);
            await Assert.That(response.StatusCode).IsEqualTo(201U);
            await Assert.That(Marshal.PtrToStringUTF8(response.ContentTypeUtf8)).IsEqualTo("application/json");
            await Assert.That(Marshal.PtrToStringUTF8(response.ReasonPhraseUtf8)).IsEqualTo("Created");
            string responseHeaders = Marshal.PtrToStringUTF8(response.HeadersUtf8)!;
            await Assert.That(responseHeaders).Contains("X-Request-Id: abc-123");
            await Assert.That(responseHeaders).Contains($"Access-Control-Allow-Origin: {origin}");
            await Assert.That(responseHeaders).Contains("Access-Control-Allow-Credentials: true");
        }
        finally {
            Release(ref response);
            Marshal.FreeCoTaskMem(uriPointer);
            Marshal.FreeCoTaskMem(methodPointer);
            Marshal.FreeCoTaskMem(originNamePointer);
            Marshal.FreeCoTaskMem(originValuePointer);
            Marshal.FreeCoTaskMem(headerPointer);
            Marshal.FreeCoTaskMem(bodyPointer);
        }
    }

    [Test]
    public async Task Callback_RejectsRequestBodyOverConfiguredLimit(CancellationToken ct = default) {
        // Arrange
        var store = new InfiniFrameEventsStore();
        store.CustomSchemeRequestHandlers.Add("asset", (_, _) => new CustomSchemeResponse());
        var events = new InfiniFrameEvents(store, NullLogger<InfiniFrameEvents>.Instance);
        Mock<IInfiniFrameWindow> window = MockFactory.CreateWindowMock();
        window.Id.Returns(Guid.NewGuid());
        events.AssignToWindow(window.Object);
        var requestDescriptor = new CustomSchemeRequestDescriptor {
            StructSize = (uint)Marshal.SizeOf<CustomSchemeRequestDescriptor>(),
            AbiVersion = CustomSchemeRequestDescriptor.CurrentAbiVersion,
            UriUtf8 = Marshal.StringToCoTaskMemUTF8("asset://localhost/large"),
            MethodUtf8 = Marshal.StringToCoTaskMemUTF8("POST"),
            BodyLength = (ulong)CustomSchemeTransportLimits.MaximumRequestBodyBytes + 1
        };
        object?[] callbackArguments = [requestDescriptor, new CustomSchemeResponseDescriptor()];
        MethodInfo callback = typeof(InfiniFrameEvents).GetMethod(
            "OnCustomSchemeNative",
            BindingFlags.Instance | BindingFlags.NonPublic
        )!;

        // Act
        int handled = (int)callback.Invoke(events, callbackArguments)!;

        // Assert
        await Assert.That(handled).IsEqualTo(0);
        await Assert.That(((CustomSchemeResponseDescriptor)callbackArguments[1]!).OwnerContext)
            .IsEqualTo(IntPtr.Zero);
        Marshal.FreeCoTaskMem(requestDescriptor.UriUtf8);
        Marshal.FreeCoTaskMem(requestDescriptor.MethodUtf8);
    }

    [Test]
    public async Task Callback_DisallowedOrigin_DoesNotEmitHandlerSuppliedCorsHeaders(CancellationToken ct = default) {
        // Arrange
        var store = new InfiniFrameEventsStore();
        store.CustomSchemeRegistrationOptions.Add("asset", new CustomSchemeOptions {
            EnableCors = true,
            AllowedOrigins = ["https://trusted.example"]
        });
        store.CustomSchemeRequestHandlers.Add("asset", (_, _) => new CustomSchemeResponse {
            Headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
                ["Access-Control-Allow-Origin"] = ["https://attacker.example"],
                ["Access-Control-Allow-Credentials"] = ["true"],
                ["Content-Type"] = ["text/plain"]
            }
        });
        var events = new InfiniFrameEvents(store, NullLogger<InfiniFrameEvents>.Instance);
        Mock<IInfiniFrameWindow> window = MockFactory.CreateWindowMock();
        window.Id.Returns(Guid.NewGuid());
        events.AssignToWindow(window.Object);

        // Act
        (int handled, CustomSchemeResponseDescriptor response) = InvokeRequest(
            events,
            "asset://localhost/data",
            "https://attacker.example"
        );
        try {
            // Assert
            string responseHeaders = Marshal.PtrToStringUTF8(response.HeadersUtf8)!;
            await Assert.That(handled).IsEqualTo(1);
            await Assert.That(responseHeaders).DoesNotContain("Access-Control-Allow-Origin");
            await Assert.That(responseHeaders).DoesNotContain("Access-Control-Allow-Credentials");
        }
        finally {
            Release(ref response);
        }
    }

    private static (int Handled, CustomSchemeResponseDescriptor Response) InvokeRequest(
        InfiniFrameEvents events,
        string uri,
        string origin
    ) {
        IntPtr uriPointer = Marshal.StringToCoTaskMemUTF8(uri);
        IntPtr methodPointer = Marshal.StringToCoTaskMemUTF8("GET");
        IntPtr originNamePointer = Marshal.StringToCoTaskMemUTF8("Origin");
        IntPtr originValuePointer = Marshal.StringToCoTaskMemUTF8(origin);
        IntPtr headerPointer = Marshal.AllocCoTaskMem(Marshal.SizeOf<CustomSchemeHeaderDescriptor>());
        try {
            Marshal.StructureToPtr(new CustomSchemeHeaderDescriptor {
                NameUtf8 = originNamePointer,
                ValueUtf8 = originValuePointer
            }, headerPointer, fDeleteOld: false);
            var request = new CustomSchemeRequestDescriptor {
                StructSize = (uint)Marshal.SizeOf<CustomSchemeRequestDescriptor>(),
                AbiVersion = CustomSchemeRequestDescriptor.CurrentAbiVersion,
                UriUtf8 = uriPointer,
                MethodUtf8 = methodPointer,
                Headers = headerPointer,
                HeaderCount = 1
            };
            object?[] arguments = [request, new CustomSchemeResponseDescriptor()];
            MethodInfo callback = typeof(InfiniFrameEvents).GetMethod(
                "OnCustomSchemeNative",
                BindingFlags.Instance | BindingFlags.NonPublic
            )!;
            int handled = (int)callback.Invoke(events, arguments)!;
            return (handled, (CustomSchemeResponseDescriptor)arguments[1]!);
        }
        finally {
            Marshal.FreeCoTaskMem(uriPointer);
            Marshal.FreeCoTaskMem(methodPointer);
            Marshal.FreeCoTaskMem(originNamePointer);
            Marshal.FreeCoTaskMem(originValuePointer);
            Marshal.FreeCoTaskMem(headerPointer);
        }
    }

    private static void Release(ref CustomSchemeResponseDescriptor response) {
        if (response.OwnerContext == IntPtr.Zero) return;
        var release = Marshal.GetDelegateForFunctionPointer<CppReleaseCustomSchemeResponseCallback>(response.Release);
        release(response.OwnerContext);
        response = default;
    }
}
