namespace Spectara.Revela.Features.Packages.Services;

/// <summary>
/// Resource limits applied while downloading and extracting NuGet packages.
/// </summary>
internal sealed record PackageSizeLimits
{
    private const long Mebibyte = 1024 * 1024;

    internal static PackageSizeLimits Default { get; } = new();

    internal long MaxCompressedBytes { get; init; } = 100 * Mebibyte;

    internal long MaxExpandedEntryBytes { get; init; } = 128 * Mebibyte;

    internal long MaxExpandedTotalBytes { get; init; } = 256 * Mebibyte;
}

/// <summary>
/// A write-only stream wrapper that rejects data beyond a fixed byte limit.
/// </summary>
internal sealed class BoundedWriteStream(Stream inner, long maximumLength) : Stream
{
    private long length;

    public override bool CanRead => false;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => length;

    public override long Position
    {
        get => length;
        set => throw new NotSupportedException();
    }

    public override void Flush() => inner.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken) =>
        inner.FlushAsync(cancellationToken);

    public override int Read(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) =>
        throw new NotSupportedException();

    public override void SetLength(long value) =>
        throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count)
    {
        AddLength(count);
        inner.Write(buffer, offset, count);
    }

    public override void Write(ReadOnlySpan<byte> buffer)
    {
        AddLength(buffer.Length);
        inner.Write(buffer);
    }

    public override async Task WriteAsync(
        byte[] buffer,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        AddLength(count);
        await inner.WriteAsync(buffer.AsMemory(offset, count), cancellationToken);
    }

    public override async ValueTask WriteAsync(
        ReadOnlyMemory<byte> buffer,
        CancellationToken cancellationToken = default)
    {
        AddLength(buffer.Length);
        await inner.WriteAsync(buffer, cancellationToken);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        try
        {
            await inner.DisposeAsync();
        }
        finally
        {
            await base.DisposeAsync();
            GC.SuppressFinalize(this);
        }
    }

    private void AddLength(int count)
    {
        if (count < 0 || length > maximumLength - count)
        {
            throw new InvalidDataException($"Package exceeds the maximum compressed size of {maximumLength} bytes.");
        }

        length += count;
    }
}
