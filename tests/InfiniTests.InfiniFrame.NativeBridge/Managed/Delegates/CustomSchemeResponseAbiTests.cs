// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Runtime.InteropServices;
using InfiniFrame.NativeBridge;
using InfiniFrame.NativeBridge.Delegates;

namespace InfiniTests.InfiniFrame.NativeBridge.Managed.Delegates;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
public class CustomSchemeResponseAbiTests {
    [Test]
    public async Task ReversePInvokeStrings_UsePlatformNativeEncoding(CancellationToken ct = default) {
        // Arrange
        Type[] delegates = [
            typeof(CppWebMessageReceivedCallback),
            typeof(CppWebResourceRequestedCallback),
            typeof(CppDebugEventCallback)
        ];

        // Act & Assert
        foreach (Type delegateType in delegates) {
            UnmanagedFunctionPointerAttribute? interop = delegateType.GetCustomAttributes(typeof(UnmanagedFunctionPointerAttribute), false)
                .Cast<UnmanagedFunctionPointerAttribute>()
                .Single();
            // Ansi (the default) maps to the platform native encoding: UTF-8 on all platforms,
            // matching AutoString = const char* in Basic.h.
            await Assert.That(interop.CharSet).IsEqualTo(CharSet.Ansi);
        }
    }

    [Test]
    public async Task ClosingCallback_UsesOneByteCancellationResult(CancellationToken ct = default) {
        // Arrange
        // Act
        Type returnType = typeof(CppClosingCallback).GetMethod("Invoke")!.ReturnType;

        // Assert
        await Assert.That(returnType).IsEqualTo(typeof(byte));
    }

    [Test]
    public async Task Layout_MatchesNativeVersionThreeAbi(CancellationToken ct = default) {
        // Arrange
        // Act
        int expectedSize = IntPtr.Size == 8 ? 80 : 52;

        // Assert
        await Assert.That(Marshal.SizeOf<CustomSchemeResponseDescriptor>()).IsEqualTo(expectedSize);
        await Assert.That(Marshal.OffsetOf<CustomSchemeResponseDescriptor>(nameof(CustomSchemeResponseDescriptor.ContentLength)).ToInt32())
            .IsEqualTo(16);
        await Assert.That(Marshal.OffsetOf<CustomSchemeResponseDescriptor>(nameof(CustomSchemeResponseDescriptor.Body)).ToInt32())
            .IsEqualTo(24);
        await Assert.That(Marshal.OffsetOf<CustomSchemeResponseDescriptor>(nameof(CustomSchemeResponseDescriptor.ReadBody)).ToInt32())
            .IsEqualTo(IntPtr.Size == 8 ? 72 : 48);
    }

    [Test]
    public async Task RequestLayout_MatchesNativeVersionTwoAbi(CancellationToken ct = default) {
        // Arrange
        // Act
        // Assert
        if (IntPtr.Size == 8) {
            await Assert.That(Marshal.SizeOf<CustomSchemeRequestDescriptor>()).IsEqualTo(72);
            await Assert.That(Marshal.OffsetOf<CustomSchemeRequestDescriptor>(
                nameof(CustomSchemeRequestDescriptor.Body)).ToInt32()).IsEqualTo(40);
            await Assert.That(Marshal.OffsetOf<CustomSchemeRequestDescriptor>(
                nameof(CustomSchemeRequestDescriptor.ReadBody)).ToInt32()).IsEqualTo(56);
            await Assert.That(Marshal.SizeOf<CustomSchemeHeaderDescriptor>()).IsEqualTo(16);
        }

#pragma warning disable TUnitAssertions0005
        await Assert.That(CustomSchemeRequestDescriptor.CurrentAbiVersion).IsEqualTo(2U);
#pragma warning restore TUnitAssertions0005
    }

    [Test]
    public async Task Constants_AreStableAndBoundedForPlatformApis(CancellationToken ct = default) {
        // Arrange & Act
        // Assert
#pragma warning disable TUnitAssertions0005

        await Assert.That(CustomSchemeResponseDescriptor.CurrentAbiVersion).IsEqualTo(3U);
        await Assert.That(CustomSchemeResponseDescriptor.BufferedBodyKind).IsEqualTo(1U);
        await Assert.That(CustomSchemeResponseDescriptor.StreamBodyKind).IsEqualTo(2U);
        await Assert.That(CustomSchemeResponseDescriptor.MaxBufferedBodyBytes).IsLessThanOrEqualTo((ulong)int.MaxValue);
        await Assert.That(CustomSchemeResponseDescriptor.MaxContentTypeBytes).IsEqualTo(1024);

#pragma warning restore TUnitAssertions0005
    }

    [Test]
    public async Task NativeConsumer_OnCurrentPlatform_ValidatesCopiesAndReleasesExactlyOnce(CancellationToken ct = default) {
        // Arrange
        const int requestCount = 10_000;
        int releaseCount = 0;
        CppReleaseCustomSchemeResponseCallback release = ownerContext => {
            Marshal.FreeCoTaskMem(ownerContext);

            // ReSharper disable once AccessToModifiedClosure
            Interlocked.Increment(ref releaseCount);
        };
        IntPtr releaseCallback = Marshal.GetFunctionPointerForDelegate(release);
        CppWebResourceRequestedCallback responseDelegate = Response;
        IntPtr callback = Marshal.GetFunctionPointerForDelegate(responseDelegate);

        // Act
        for (int i = 0; i < requestCount; i++) {
            InfiniFrameNativeInteropStatus status = InfiniFrameNativeTesting.ConsumeCustomSchemeResponse(
                callback, out ulong length, out uint byteSum, out int valid);
            if (status != InfiniFrameNativeInteropStatus.Success || valid != 1 || length != 4 || byteSum != 10)
                throw new InvalidOperationException($"Native ABI validation failed at request {i}.");
        }

        // Native code only sees the unmanaged thunks, so keep their delegate owners rooted through the last callback.
        GC.KeepAlive(responseDelegate);
        GC.KeepAlive(release);

        // Assert
        await Assert.That(Volatile.Read(ref releaseCount)).IsEqualTo(requestCount);
        return;

        int Response(ref CustomSchemeRequestDescriptor _, ref CustomSchemeResponseDescriptor value) {
            return CreateResponse(releaseCallback, ref value);
        }
    }

    [Test]
    [NotInParallelInfiniTests]
    public async Task NativeConsumer_ConcurrentCallbacks_KeepEachResponseAliveUntilNativeRelease(CancellationToken ct = default) {
        // Arrange
        const int requestCount = 1_024;
        int releaseCount = 0;
        CppReleaseCustomSchemeResponseCallback release = ownerContext => {
            Marshal.FreeCoTaskMem(ownerContext);

            // ReSharper disable once AccessToModifiedClosure
            Interlocked.Increment(ref releaseCount);
        };
        IntPtr releaseCallback = Marshal.GetFunctionPointerForDelegate(release);
        CppWebResourceRequestedCallback responseDelegate = Response;
        IntPtr callback = Marshal.GetFunctionPointerForDelegate(responseDelegate);

        Task[] requests = [
            .. Enumerable.Range(0, requestCount)
                .Select(_ => Task.Run(action: () => {
                    ct.ThrowIfCancellationRequested();
                    InfiniFrameNativeInteropStatus status = InfiniFrameNativeTesting.ConsumeCustomSchemeResponse(
                        callback, out ulong length, out uint byteSum, out int valid);
                    if (status != InfiniFrameNativeInteropStatus.Success || valid != 1 || length != 4 || byteSum != 10)
                        throw new InvalidOperationException("Concurrent native ABI validation failed.");
                }, ct))
        ];

        // Act
        await Task.WhenAll(requests);
        // The worker closures capture the function pointer, not the delegate that owns its unmanaged thunk.
        GC.KeepAlive(responseDelegate);
        GC.KeepAlive(release);

        // Assert
        await Assert.That(Volatile.Read(ref releaseCount)).IsEqualTo(requestCount);
        return;

        int Response(ref CustomSchemeRequestDescriptor _, ref CustomSchemeResponseDescriptor value) {
            return CreateResponse(releaseCallback, ref value);
        }
    }

    // ReSharper disable once RedundantAssignment
    private static int CreateResponse(IntPtr releaseCallback, ref CustomSchemeResponseDescriptor response) {
        byte[] contentType = [.. "application/test\0"u8];
        byte[] reasonPhrase = [.. "OK\0"u8];
        byte[] headers = [0];
        const int bodyLength = 4;
        IntPtr storage = Marshal.AllocCoTaskMem(bodyLength + contentType.Length + reasonPhrase.Length + headers.Length);
        Marshal.Copy(new byte[] { 1, 2, 3, 4 }, 0, storage, bodyLength);
        Marshal.Copy(contentType, 0, IntPtr.Add(storage, bodyLength), contentType.Length);
        IntPtr reasonPointer = IntPtr.Add(storage, bodyLength + contentType.Length);
        Marshal.Copy(reasonPhrase, 0, reasonPointer, reasonPhrase.Length);
        IntPtr headersPointer = IntPtr.Add(reasonPointer, reasonPhrase.Length);
        Marshal.Copy(headers, 0, headersPointer, headers.Length);
        response = new CustomSchemeResponseDescriptor {
            StructSize = (uint)Marshal.SizeOf<CustomSchemeResponseDescriptor>(),
            AbiVersion = CustomSchemeResponseDescriptor.CurrentAbiVersion,
            StatusCode = 200,
            BodyKind = CustomSchemeResponseDescriptor.BufferedBodyKind,
            ContentLength = bodyLength,
            Body = storage,
            ContentTypeUtf8 = IntPtr.Add(storage, bodyLength),
            OwnerContext = storage,
            Release = releaseCallback,
            ReasonPhraseUtf8 = reasonPointer,
            HeadersUtf8 = headersPointer
        };
        return 1;
    }
}
