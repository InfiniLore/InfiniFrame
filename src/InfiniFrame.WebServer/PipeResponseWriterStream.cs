// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
// ---------------------------------------------------------------------------------------------------------------------
// Imports
// --------------------------------------------------------------------------------------------------------------------- 
using System.IO.Pipelines;

namespace InfiniFrame.WebServer;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
/// <summary>Bounds queued response bytes and applies backpressure to the ASP.NET Core producer.</summary>
internal sealed class PipeResponseWriterStream(PipeWriter writer) : Stream {
    private const int MaximumWriteChunkBytes = 64 * 1024;
    private Func<CancellationToken, Task>? _startResponse;
    private int _completed;
    private int _responseStarted;

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => Volatile.Read(ref _completed) == 0;
    public override long Length => throw new NotSupportedException();
    public override long Position {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush()
        => FlushAsync(CancellationToken.None).GetAwaiter().GetResult();

    public override async Task FlushAsync(CancellationToken cancellationToken) {
        await EnsureResponseStartedAsync(cancellationToken).ConfigureAwait(false);
        await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public override void Write(byte[] buffer, int offset, int count)
        => WriteAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

    public override void Write(ReadOnlySpan<byte> buffer) {
        byte[] copy = buffer.ToArray();
        Write(copy, 0, copy.Length);
    }

    public override Task WriteAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken
    ) => WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default
    ) {
        await EnsureResponseStartedAsync(cancellationToken).ConfigureAwait(false);
        while (!buffer.IsEmpty) {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _completed) != 0, this);
            Memory<byte> destination = writer.GetMemory(Math.Min(buffer.Length, MaximumWriteChunkBytes));
            int count = Math.Min(destination.Length, buffer.Length);
            buffer.Span[..count].CopyTo(destination.Span);
            writer.Advance(count);
            FlushResult result = await writer.FlushAsync(cancellationToken).ConfigureAwait(false);
            if (result.IsCanceled)
                throw new OperationCanceledException(cancellationToken);
            if (result.IsCompleted)
                throw new IOException("The custom-scheme response reader closed before the response completed.");
            buffer = buffer[count..];
        }
    }

    internal void SetResponseStarter(Func<CancellationToken, Task> startResponse)
        => _startResponse = startResponse;

    private async Task EnsureResponseStartedAsync(CancellationToken cancellationToken) {
        Func<CancellationToken, Task>? startResponse = _startResponse;
        if (startResponse is not null && Interlocked.Exchange(ref _responseStarted, 1) == 0)
            await startResponse(cancellationToken).ConfigureAwait(false);
    }

    public void Complete(Exception? exception = null) {
        if (Interlocked.Exchange(ref _completed, 1) != 0)
            return;

        writer.Complete(exception);
    }

    protected override void Dispose(bool disposing) {
        if (disposing)
            Complete();
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync() {
        Complete();
        await base.DisposeAsync().ConfigureAwait(false);
        // ReSharper disable once GCSuppressFinalizeForTypeWithoutDestructor
        GC.SuppressFinalize(this);
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}
