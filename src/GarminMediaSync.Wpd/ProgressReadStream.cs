namespace GarminMediaSync.Wpd;

/// <summary>Read-only pass-through stream that reports read progress and honors cancellation.</summary>
internal sealed class ProgressReadStream : Stream
{
    private readonly Stream inner;
    private readonly long totalLength;
    private readonly Action<double>? onProgress;
    private readonly CancellationToken cancellationToken;
    private long readSoFar;

    public ProgressReadStream(Stream inner, long totalLength, Action<double>? onProgress, CancellationToken cancellationToken)
    {
        this.inner = inner;
        this.totalLength = totalLength;
        this.onProgress = onProgress;
        this.cancellationToken = cancellationToken;
    }

    public override bool CanRead => true;
    public override bool CanSeek => inner.CanSeek;
    public override bool CanWrite => false;
    public override long Length => totalLength;
    public override long Position
    {
        get => readSoFar;
        set => throw new NotSupportedException();
    }

    public override void Flush() { }

    public override int Read(byte[] buffer, int offset, int count)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var read = inner.Read(buffer, offset, count);
        readSoFar += read;
        if (totalLength > 0) onProgress?.Invoke((double)readSoFar / totalLength);
        return read;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
