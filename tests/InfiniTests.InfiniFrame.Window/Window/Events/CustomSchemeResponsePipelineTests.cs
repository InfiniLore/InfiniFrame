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
public class CustomSchemeResponsePipelineTests {
    [Test]
    public async Task Callback_ProducesVersionedOwnedUtf8Response(CancellationToken ct = default) {
        // Arrange
        byte[] expected = [0, 1, 2, 255];
        InfiniFrameEvents events = CreateEvents((_, _) => (new MemoryStream(expected), "application/test"));
        var response = new CustomSchemeResponseDescriptor();

        // Act
        int handled = events.OnCustomScheme("app://asset", ref response);
        try {
            // Assert
            await Assert.That(handled).IsEqualTo(1);
            await Assert.That(response.StructSize).IsEqualTo((uint)Marshal.SizeOf<CustomSchemeResponseDescriptor>());
            await Assert.That(response.AbiVersion).IsEqualTo(CustomSchemeResponseDescriptor.CurrentAbiVersion);
            await Assert.That(response.BodyKind).IsEqualTo(CustomSchemeResponseDescriptor.BufferedBodyKind);
            await Assert.That(response.ContentLength).IsEqualTo((ulong)expected.Length);
            await Assert.That(Marshal.PtrToStringUTF8(response.ContentTypeUtf8)).IsEqualTo("application/test");

            byte[] actual = new byte[expected.Length];
            Marshal.Copy(response.Body, actual, 0, actual.Length);
            await Assert.That(actual).IsEquivalentTo(expected);
        }
        finally {
            Release(ref response);
        }
    }

    [Test]
    public async Task Callback_EmptyBodyStillHasOneExplicitOwner(CancellationToken ct = default) {
        // Arrange
        InfiniFrameEvents events = CreateEvents((_, _) => (new MemoryStream(), null));
        var response = new CustomSchemeResponseDescriptor();

        // Act
        int handled = events.OnCustomScheme("app://empty", ref response);
        try {
            // Assert
            await Assert.That(handled).IsEqualTo(1);
            await Assert.That(response.ContentLength).IsEqualTo(0UL);
            await Assert.That(response.Body).IsEqualTo(IntPtr.Zero);
            await Assert.That(response.OwnerContext).IsNotEqualTo(IntPtr.Zero);
            await Assert.That(Marshal.PtrToStringUTF8(response.ContentTypeUtf8)).IsEqualTo("application/octet-stream");
        }
        finally {
            Release(ref response);
        }
    }

    [Test]
    public async Task Callback_PullStreamsLargeResponseInBoundedChunks(CancellationToken ct = default) {
        // Arrange
        const int expectedLength = 2 * 1024 * 1024 + 17;
        long allocationsBefore = GetActiveAllocationCount();
        var store = new InfiniFrameEventsStore();
        store.CustomSchemeRegistrationOptions.Add(
            "app",
            new CustomSchemeOptions { EnableStreamingResponses = true }
        );
        store.CustomSchemeRequestHandlers.Add(
            "app",
            (_, _) => new CustomSchemeResponse {
                Body = new GeneratedBodyStream(expectedLength),
                Headers = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
                    ["Content-Type"] = ["application/octet-stream"]
                }
            }
        );
        var events = new InfiniFrameEvents(store, NullLogger<InfiniFrameEvents>.Instance);
        Mock<IInfiniFrameWindow> window = MockFactory.CreateWindowMock();
        window.Id.Returns(Guid.NewGuid());
        events.AssignToWindow(window.Object);
        var response = new CustomSchemeResponseDescriptor();

        // Act
        int handled = events.OnCustomScheme("app://stream/large", ref response);
        int totalBytes = 0;
        var read = Marshal.GetDelegateForFunctionPointer<CppReadCustomSchemeResponseCallback>(response.ReadBody);
        IntPtr buffer = Marshal.AllocHGlobal(16 * 1024);
        try {
            while (true) {
                int succeeded = read(response.OwnerContext, buffer, 16 * 1024, out ulong bytesRead);
                if (succeeded == 0)
                    throw new InvalidOperationException("The native response stream reader failed.");
                if (bytesRead == 0)
                    break;
                totalBytes = checked(totalBytes + (int)bytesRead);
            }
        }
        finally {
            Marshal.FreeHGlobal(buffer);
            Release(ref response);
        }

        // Assert
        await Assert.That(handled).IsEqualTo(1);
        await Assert.That(response).IsEqualTo(default);
        await Assert.That(totalBytes).IsEqualTo(expectedLength);
        await Assert.That(GetActiveAllocationCount()).IsEqualTo(allocationsBefore);
    }

    [Test]
    public async Task Callback_StreamResponseCanExceedBufferedBodyLimit() {
        // Arrange
        long responseLength = checked((long)CustomSchemeResponseDescriptor.MaxBufferedBodyBytes + 1);
        var store = new InfiniFrameEventsStore();
        store.CustomSchemeRegistrationOptions.Add(
            "app",
            new CustomSchemeOptions { EnableStreamingResponses = true }
        );
        store.CustomSchemeRequestHandlers.Add(
            "app",
            (_, _) => new CustomSchemeResponse {
                Body = new GeneratedSeekableBodyStream(responseLength)
            }
        );
        var events = new InfiniFrameEvents(store, NullLogger<InfiniFrameEvents>.Instance);
        Mock<IInfiniFrameWindow> window = MockFactory.CreateWindowMock();
        window.Id.Returns(Guid.NewGuid());
        events.AssignToWindow(window.Object);
        var response = new CustomSchemeResponseDescriptor();

        // Act
        int handled = events.OnCustomScheme("app://stream/unbounded", ref response);
        byte[] firstChunk = new byte[32 * 1024];
        IntPtr unmanagedBuffer = Marshal.AllocHGlobal(firstChunk.Length);
        try {
            var read = Marshal.GetDelegateForFunctionPointer<CppReadCustomSchemeResponseCallback>(
                response.ReadBody
            );
            int succeeded = read(response.OwnerContext, unmanagedBuffer, (ulong)firstChunk.Length, out ulong bytesRead);
            Marshal.Copy(unmanagedBuffer, firstChunk, 0, checked((int)bytesRead));

            // Assert
            await Assert.That(handled).IsEqualTo(1);
            await Assert.That(response.BodyKind).IsEqualTo(CustomSchemeResponseDescriptor.StreamBodyKind);
            await Assert.That(response.ContentLength).IsEqualTo(checked((ulong)responseLength));
            await Assert.That(succeeded).IsEqualTo(1);
            await Assert.That(bytesRead).IsEqualTo((ulong)firstChunk.Length);
            await Assert.That(firstChunk.All(static value => value == (byte)'s')).IsTrue();
        }
        finally {
            Marshal.FreeHGlobal(unmanagedBuffer);
            Release(ref response);
        }
    }

    [Test]
    public async Task Callback_RejectsOversizedSeekableStreamWithoutAllocating(CancellationToken ct = default) {
        // Arrange
        long before = GetActiveAllocationCount();
        InfiniFrameEvents events = CreateEvents((_, _) => (new DeclaredLengthStream(
            checked((long)CustomSchemeResponseDescriptor.MaxBufferedBodyBytes + 1)), "application/octet-stream"));
        var response = new CustomSchemeResponseDescriptor();

        // Act
        int handled = events.OnCustomScheme("app://too-large", ref response);

        // Assert
        await Assert.That(handled).IsEqualTo(0);
        await Assert.That(response.OwnerContext).IsEqualTo(IntPtr.Zero);
        await Assert.That(GetActiveAllocationCount()).IsEqualTo(before);
    }

    [Test]
    public async Task Callback_RejectsHeaderInjectionAndDoesNotLeak(CancellationToken ct = default) {
        // Arrange
        long before = GetActiveAllocationCount();
        InfiniFrameEvents events = CreateEvents((_, _) => (new MemoryStream([1]), "text/plain\r\nInjected: yes"));
        var response = new CustomSchemeResponseDescriptor();

        // Act
        int handled = events.OnCustomScheme("app://invalid", ref response);

        // Assert
        await Assert.That(handled).IsEqualTo(0);
        await Assert.That(response.OwnerContext).IsEqualTo(IntPtr.Zero);
        await Assert.That(GetActiveAllocationCount()).IsEqualTo(before);
    }

    [Test]
    public async Task Callback_HandlerExceptionNeverCrossesAbiBoundary(CancellationToken ct = default) {
        // Arrange
        InfiniFrameEvents events = CreateEvents((_, _) => throw new InvalidOperationException("boom"));
        var response = new CustomSchemeResponseDescriptor();

        // Act
        int handled = events.OnCustomScheme("app://throws", ref response);

        // Assert
        await Assert.That(handled).IsEqualTo(0);
        await Assert.That(response).IsEqualTo(default);
    }

    [Test]
    public async Task Callback_RepeatedRequestsReleaseEveryAllocation(CancellationToken ct = default) {
        // Arrange
        const int requestCount = 10_000;
        long before = GetActiveAllocationCount();
        InfiniFrameEvents events = CreateEvents((_, _) => (
            new MemoryStream([.. "stress-response"u8]), "text/plain"));

        // Act
        for (int i = 0; i < requestCount; i++) {
            var response = new CustomSchemeResponseDescriptor();
            int handled = events.OnCustomScheme($"app://stress/{i}", ref response);
            if (handled != 1) throw new InvalidOperationException($"Request {i} was not handled.");

            Release(ref response);
        }

        // Assert
        await Assert.That(GetActiveAllocationCount()).IsEqualTo(before);
    }

    private static InfiniFrameEvents CreateEvents(
        Func<IInfiniFrameWindow, string, (Stream? Data, string? ContentType)> handler
    ) {
        var store = new InfiniFrameEventsStore();
        store.CustomScheme.Add("app", handler);
        var events = new InfiniFrameEvents(store, NullLogger<InfiniFrameEvents>.Instance);
        Mock<IInfiniFrameWindow> window = MockFactory.CreateWindowMock();
        window.Id.Returns(Guid.NewGuid());
        events.AssignToWindow(window.Object);
        return events;
    }

    private static void Release(ref CustomSchemeResponseDescriptor response) {
        if (response.OwnerContext == IntPtr.Zero) return;

        var release = Marshal.GetDelegateForFunctionPointer<CppReleaseCustomSchemeResponseCallback>(response.Release);
        release(response.OwnerContext);
        response = default;
    }

    private static long GetActiveAllocationCount() => (long)typeof(InfiniFrameEvents)
        .GetField("_activeCustomSchemeResponseAllocations", BindingFlags.Static | BindingFlags.NonPublic)!
        .GetValue(null)!;

    private sealed class DeclaredLengthStream(long length) : Stream {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get; set; }
        public override void Flush() {}
        public override int Read(byte[] buffer, int offset, int count) => 0;
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class GeneratedBodyStream(int length) : Stream {
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) {
            int bytesToRead = Math.Min(count, length - _position);
            if (bytesToRead <= 0)
                return 0;

            Array.Fill(buffer, (byte)'x', offset, bytesToRead);
            _position += bytesToRead;
            return bytesToRead;
        }

        public override void Flush() {}
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class GeneratedSeekableBodyStream(long length) : Stream {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get; set; }

        public override int Read(byte[] buffer, int offset, int count) {
            int bytesToRead = checked((int)Math.Min(count, length - Position));
            if (bytesToRead <= 0)
                return 0;
            Array.Fill(buffer, (byte)'s', offset, bytesToRead);
            Position += bytesToRead;
            return bytesToRead;
        }

        public override long Seek(long offset, SeekOrigin origin) {
            Position = origin switch {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => checked(Position + offset),
                SeekOrigin.End => checked(length + offset),
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            return Position;
        }

        public override void Flush() {}
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
