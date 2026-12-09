// ---------------------------------------------------------------------------------------------------------------------
// Imports
// ---------------------------------------------------------------------------------------------------------------------
using System.Buffers;
using System.IO.Pipelines;

namespace InfiniFrame.WebServer;
// ---------------------------------------------------------------------------------------------------------------------
// Code
// ---------------------------------------------------------------------------------------------------------------------
internal sealed record InProcessResponseHead(
    int StatusCode,
    string? ReasonPhrase,
    Dictionary<string, string[]> Headers
);

internal sealed class PipeInputStream(PipeReader reader, CancellationToken cancellationToken) : Stream {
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
            ReadResult result = reader.ReadAsync(cancellationToken).AsTask().GetAwaiter().GetResult();
            ReadOnlySequence<byte> source = result.Buffer;
            if (result.IsCanceled) {
                reader.AdvanceTo(source.Start, source.End);
                throw new OperationCanceledException(cancellationToken);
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

    protected override void Dispose(bool disposing) {
        if (disposing && Interlocked.Exchange(ref _disposed, 1) == 0)
            reader.Complete();
        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
            await reader.CompleteAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
        GC.SuppressFinalize(this);
    }

    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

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
        GC.SuppressFinalize(this);
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
}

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
        GC.SuppressFinalize(this);
    }

    public override void Flush() => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>Keeps request-body and cancellation resources alive until the response is consumed.</summary>
internal sealed class InProcessResponseLifetime : IDisposable {
    private readonly CancellationTokenSource _timeoutSource;
    private readonly CancellationTokenSource _requestCancellation;
    private readonly Stream? _requestBody;
    private int _requestCompleted;
    private int _responseStreamClosed;
    private int _disposed;

    internal InProcessResponseLifetime(
        TimeSpan timeout,
        Stream? requestBody,
        CancellationToken serverStopping
    ) {
        _timeoutSource = new CancellationTokenSource(timeout);
        _requestCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            serverStopping,
            _timeoutSource.Token
        );
        RequestCancellationToken = _requestCancellation.Token;
        _requestBody = requestBody;
    }

    internal CancellationToken RequestCancellationToken { get; }

    internal void RequestCompleted() {
        if (Interlocked.Exchange(ref _requestCompleted, 1) == 0)
            _requestBody?.Dispose();
        TryDispose();
    }

    internal void ResponseStreamClosed() {
        if (Interlocked.Exchange(ref _responseStreamClosed, 1) == 0) {
            try {
                _requestCancellation.Cancel();
            }
            catch (ObjectDisposedException) {
            }
        }
        TryDispose();
    }

    public void Dispose() {
        RequestCompleted();
        ResponseStreamClosed();
    }

    private void TryDispose() {
        if (Volatile.Read(ref _requestCompleted) == 0 || Volatile.Read(ref _responseStreamClosed) == 0
            || Interlocked.Exchange(ref _disposed, 1) != 0)
            return;

        _requestCancellation.Dispose();
        _timeoutSource.Dispose();
    }
}
