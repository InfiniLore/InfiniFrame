// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Buffers;
using System.IO.Pipelines;

namespace InfiniFrame.WebServer;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed class PipeResponseBodyStream(
    PipeReader reader,
    InProcessResponseLifetime lifetime
) : Stream {
    private int _disposed;

    public override bool CanRead => Volatile.Read(ref _disposed) == 0;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count)
        => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer) {
        if (buffer.IsEmpty)
            return 0;
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        while (true) {
            ReadResult result = reader.ReadAsync(lifetime.RequestCancellationToken)
                .AsTask()
                .GetAwaiter()
                .GetResult();
            ReadOnlySequence<byte> source = result.Buffer;
            if (result.IsCanceled) {
                reader.AdvanceTo(source.Start, source.End);
                throw new OperationCanceledException(lifetime.RequestCancellationToken);
            }

            if (!source.IsEmpty) {
                int count = checked((int)Math.Min(source.Length, buffer.Length));
                source.Slice(0, count).CopyTo(buffer[..count]);
                SequencePosition consumed = source.GetPosition(count);
                reader.AdvanceTo(consumed, source.End);
                return count;
            }

            reader.AdvanceTo(source.Start, source.End);
            if (result.IsCompleted)
                return 0;
        }
    }

    public override async ValueTask<int> ReadAsync(
        Memory<byte> buffer,
        CancellationToken cancellationToken = default
    ) {
        if (buffer.IsEmpty)
            return 0;
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            lifetime.RequestCancellationToken
        );
        while (true) {
            ReadResult result = await reader.ReadAsync(linked.Token).ConfigureAwait(false);
            ReadOnlySequence<byte> source = result.Buffer;
            if (result.IsCanceled) {
                reader.AdvanceTo(source.Start, source.End);
                throw new OperationCanceledException(linked.Token);
            }

            if (!source.IsEmpty) {
                int count = checked((int)Math.Min(source.Length, buffer.Length));
                source.Slice(0, count).CopyTo(buffer.Span[..count]);
                SequencePosition consumed = source.GetPosition(count);
                reader.AdvanceTo(consumed, source.End);
                return count;
            }

            reader.AdvanceTo(source.Start, source.End);
            if (result.IsCompleted)
                return 0;
        }
    }

    protected override void Dispose(bool disposing) {
        if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0) {
            reader.Complete();
            lifetime.ResponseStreamClosed();
        }
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) == 0) {
            await reader.CompleteAsync().ConfigureAwait(false);
            lifetime.ResponseStreamClosed();
        }
        await base.DisposeAsync().ConfigureAwait(false);
        // ReSharper disable once GCSuppressFinalizeForTypeWithoutDestructor
        GC.SuppressFinalize(this);
    }

    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
