// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Buffers;
using System.Runtime.InteropServices;
using InfiniFrame.NativeBridge.Delegates;

namespace InfiniFrame.Window.Events;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Managed stream adapter over a body borrowed from the native WebView callback.</summary>
internal sealed class NativeCustomSchemeRequestBodyStream : Stream {
    private readonly IntPtr _body;
    private readonly ulong _bodyLength;
    private readonly IntPtr _bodyContext;
    private readonly CppReadCustomSchemeRequestCallback? _readBody;
    private readonly long? _maximumBytes;
    private ulong _position;
    private long _bytesRead;
    private int _disposed;

    internal NativeCustomSchemeRequestBodyStream(
        IntPtr body,
        ulong bodyLength,
        IntPtr bodyContext,
        CppReadCustomSchemeRequestCallback? readBody,
        long? maximumBytes
    ) {
        _body = body;
        _bodyLength = bodyLength;
        _bodyContext = bodyContext;
        _readBody = readBody;
        _maximumBytes = maximumBytes;
    }

    public override bool CanRead => Volatile.Read(ref _disposed) == 0;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => _bodyLength == CustomSchemeRequestDescriptor.UnknownBodyLength
        ? throw new NotSupportedException()
        : checked((long)_bodyLength);
    public override long Position {
        get => checked((long)_position);
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (offset > buffer.Length - count)
            throw new ArgumentException("Offset and count exceed the buffer bounds.");
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        if (count == 0)
            return 0;

        int requested = GetAllowedReadCount(count);
        if (requested == 0)
            return ProbeForOverflow();

        int bytesRead = ReadNative(buffer, offset, requested);
        if (_maximumBytes is { } maximum && _bytesRead + bytesRead > maximum)
            throw new InvalidDataException($"Custom scheme request body exceeds the {maximum}-byte limit.");

        _position = checked(_position + (uint)bytesRead);
        _bytesRead = checked(_bytesRead + bytesRead);
        return bytesRead;
    }

    public override ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    ) {
        cancellationToken.ThrowIfCancellationRequested();
        if (buffer.IsEmpty)
            return ValueTask.FromResult(0);

        byte[] temporary = ArrayPool<byte>.Shared.Rent(buffer.Length);
        try {
            int bytesRead = Read(temporary, 0, buffer.Length);
            temporary.AsMemory(0, bytesRead).CopyTo(buffer);
            return ValueTask.FromResult(bytesRead);
        }
        finally {
            ArrayPool<byte>.Shared.Return(temporary);
        }
    }

    private int GetAllowedReadCount(int requested) {
        if (_maximumBytes is not { } maximum)
            return requested;

        long remaining = maximum - _bytesRead;
        if (remaining < 0)
            throw new InvalidDataException($"Custom scheme request body exceeds the {maximum}-byte limit.");
        if (remaining >= requested)
            return requested;

        return checked((int)remaining);
    }

    private int ProbeForOverflow() {
        if (_maximumBytes is not { } maximum)
            return 0;
        if (_bodyLength != CustomSchemeRequestDescriptor.UnknownBodyLength && _position >= _bodyLength)
            return 0;

        byte[] probe = ArrayPool<byte>.Shared.Rent(1);
        try {
            int read = ReadNative(probe, 0, 1);
            if (read == 0)
                return 0;
            throw new InvalidDataException($"Custom scheme request body exceeds the {maximum}-byte limit.");
        }
        finally {
            ArrayPool<byte>.Shared.Return(probe);
        }
    }

    private int ReadNative(byte[] buffer, int offset, int count) {
        if (_readBody is not null) {
            GCHandle pin = GCHandle.Alloc(buffer, GCHandleType.Pinned);
            try {
                IntPtr destination = IntPtr.Add(pin.AddrOfPinnedObject(), offset);
                if (_readBody(_bodyContext, destination, checked((ulong)count), out ulong bytesRead) == 0
                    || bytesRead > checked((ulong)count))
                    throw new IOException("The native WebView could not read the custom-scheme request body.");
                return checked((int)bytesRead);
            }
            finally {
                pin.Free();
            }
        }

        if (_bodyLength == CustomSchemeRequestDescriptor.UnknownBodyLength || _body == IntPtr.Zero)
            return 0;
        ulong remaining = _bodyLength - _position;
        int copyCount = checked((int)Math.Min((ulong)count, remaining));
        if (copyCount > 0)
            Marshal.Copy(IntPtr.Add(_body, checked((int)_position)), buffer, offset, copyCount);
        return copyCount;
    }

    protected override void Dispose(bool disposing) {
        Interlocked.Exchange(ref _disposed, 1);
        base.Dispose(disposing);
    }

    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
