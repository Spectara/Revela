using System.Buffers;
using System.Collections.Frozen;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Spectara.Revela.Plugins.Compress.Services;

/// <summary>
/// Compression statistics for a single format (Gzip or Brotli).
/// </summary>
internal sealed record CompressionFormatStats
{
    /// <summary>Format name (e.g., "Gzip", "Brotli").</summary>
    public required string Format { get; init; }

    /// <summary>Number of files compressed.</summary>
    public int FileCount { get; set; }

    /// <summary>Total original size in bytes.</summary>
    public long OriginalSize { get; set; }

    /// <summary>Total compressed size in bytes.</summary>
    public long CompressedSize { get; set; }

    /// <summary>Compression ratio as percentage (0-100).</summary>
    public double SavingsPercent => OriginalSize > 0
        ? (1.0 - ((double)CompressedSize / OriginalSize)) * 100
        : 0;
}

/// <summary>
/// Overall compression statistics.
/// </summary>
internal sealed record CompressionStats
{
    /// <summary>Gzip compression statistics.</summary>
    public CompressionFormatStats Gzip { get; } = new() { Format = "Gzip" };

    /// <summary>Brotli compression statistics.</summary>
    public CompressionFormatStats Brotli { get; } = new() { Format = "Brotli" };

    /// <summary>Number of files skipped (too small).</summary>
    public int SkippedCount { get; set; }

    /// <summary>Number of files whose sidecars were kept because the source did not change.</summary>
    public int UnchangedCount { get; set; }

    /// <summary>Total files processed.</summary>
    public int TotalFiles => Gzip.FileCount;

    /// <summary>Files compressed in this run (at least one sidecar written).</summary>
    public int CompressedCount => TotalFiles - UnchangedCount;
}

/// <summary>
/// Service for compressing files with Gzip and Brotli.
/// </summary>
/// <remarks>
/// Uses .NET built-in compression streams - no external dependencies needed.
/// <list type="bullet">
/// <item><see cref="GZipStream"/> - RFC 1952 compliant</item>
/// <item><see cref="BrotliStream"/> - RFC 7932 compliant</item>
/// </list>
/// </remarks>
internal sealed partial class CompressionService(ILogger<CompressionService> logger)
{
    /// <summary>Minimum file size to compress (256 bytes).</summary>
    private const int MinFileSizeBytes = 256;

    /// <summary>
    /// Each active worker keeps one 256 KiB source buffer and one 256 KiB staged output buffer
    /// in flight. The aggregate active window across all workers is capped so the compressor never
    /// holds more than 16 MiB of buffered input/output data in memory at once.
    /// </summary>
    internal const int StreamingBufferBytes = 256 * 1024;
    internal const int AggregateStreamingBufferBytes = 16 * 1024 * 1024;

    internal static int MaxDegreeOfParallelism => Math.Max(
        1,
        Math.Min(Environment.ProcessorCount, AggregateStreamingBufferBytes / (2 * StreamingBufferBytes)));

    /// <summary>Gzip compression level (maximum).</summary>
    private const CompressionLevel GzipLevel = CompressionLevel.SmallestSize;

    /// <summary>File extensions to compress.</summary>
    private static readonly FrozenSet<string> CompressibleExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".html",
        ".css",
        ".js",
        ".json",
        ".svg",
        ".xml"
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Compresses all eligible files in a directory.
    /// </summary>
    /// <param name="outputPath">Directory to scan for files.</param>
    /// <param name="ownerDirectory">The plugin's folder, which holds the ownership record.</param>
    /// <param name="progress">Progress reporter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Compression statistics.</returns>
    public async Task<CompressionStats> CompressDirectoryAsync(
        string outputPath,
        string ownerDirectory,
        IProgress<(int current, int total, string fileName)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        outputPath = Path.GetFullPath(outputPath);
        using var ownership = await CompressedSiteOwnership.OpenAsync(outputPath, ownerDirectory, cancellationToken);
        return await CompressDirectoryAsync(outputPath, ownership, progress, cancellationToken);
    }

    internal async Task<CompressionStats> CompressDirectoryAsync(
        string outputPath,
        CompressedSiteOwnership ownership,
        IProgress<(int current, int total, string fileName)>? progress = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var stats = await CompressFilesAsync(outputPath, ownership, progress, cancellationToken);
            await ownership.CommitAsync(cancellationToken);
            return stats;
        }
        catch (Exception exception)
        {
            await ownership.CommitAfterFailureAsync(exception);
            throw;
        }
    }

    private async Task<CompressionStats> CompressFilesAsync(
        string outputPath,
        CompressedSiteOwnership ownership,
        IProgress<(int current, int total, string fileName)>? progress,
        CancellationToken cancellationToken)
    {
        var stats = new CompressionStats();

        // Find all compressible files
        var files = Directory.EnumerateFiles(
                outputPath,
                "*.*",
                new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    AttributesToSkip = FileAttributes.ReparsePoint
                })
            .Where(f => CompressibleExtensions.Contains(Path.GetExtension(f)))
            .ToList();

        // Sidecars of sources that no longer exist (e.g. a deleted output file)
        await ownership.RemoveOrphansAsync(files, cancellationToken);

        if (files.Count == 0)
        {
            LogNoFilesFound(logger, outputPath);
            return stats;
        }

        LogFoundFiles(logger, files.Count, outputPath);

        var processedCount = 0;
        var lockObj = new Lock();
        var parallelism = MaxDegreeOfParallelism;

        await Parallel.ForEachAsync(
            files,
            new ParallelOptions
            {
                MaxDegreeOfParallelism = parallelism,
                CancellationToken = cancellationToken
            },
            async (filePath, ct) =>
            {
                filePath = ownership.GetSourcePath(filePath);
                var fileInfo = new FileInfo(filePath);

                // Skip small files
                if (fileInfo.Length < MinFileSizeBytes)
                {
                    await ownership.RemoveSidecarsAsync(filePath, ct);

                    lock (lockObj)
                    {
                        stats.SkippedCount++;
                    }
                    LogSkippedSmallFile(logger, filePath, fileInfo.Length);
                    return;
                }

                var source = await ComputeSourceFingerprintAsync(filePath, ct);

                // Keep sidecars compressed from identical content; compress the rest
                var gzipSize = await ownership.GetReusableLengthAsync(filePath + ".gz", source, ct);
                var brotliSize = await ownership.GetReusableLengthAsync(filePath + ".br", source, ct);
                var unchanged = gzipSize is not null && brotliSize is not null;
                if (unchanged)
                {
                    LogUnchangedFile(logger, filePath);
                }
                gzipSize ??= await CompressGzipAsync(ownership, filePath, source, ct);
                brotliSize ??= await CompressBrotliAsync(ownership, filePath, source, ct);

                // Update statistics (thread-safe)
                lock (lockObj)
                {
                    stats.Gzip.FileCount++;
                    stats.Gzip.OriginalSize += source.Length;
                    stats.Gzip.CompressedSize += gzipSize.Value;

                    stats.Brotli.FileCount++;
                    stats.Brotli.OriginalSize += source.Length;
                    stats.Brotli.CompressedSize += brotliSize.Value;

                    if (unchanged)
                    {
                        stats.UnchangedCount++;
                    }

                    processedCount++;
                }

                progress?.Report((processedCount, files.Count, Path.GetFileName(filePath)));
            });

        LogCompressionComplete(logger, stats.CompressedCount, stats.UnchangedCount, stats.SkippedCount);

        return stats;
    }

    private static async Task<SourceFingerprint> ComputeSourceFingerprintAsync(string filePath, CancellationToken ct)
    {
        await using var stream = new FileStream(
            filePath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: StreamingBufferBytes,
            options: FileOptions.SequentialScan);

        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(StreamingBufferBytes);
        var length = 0L;

        try
        {
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var read = await stream.ReadAsync(buffer.AsMemory(0, StreamingBufferBytes), ct);
                if (read == 0)
                {
                    break;
                }

                length += read;
                hasher.AppendData(buffer, 0, read);
            }

            return new SourceFingerprint(length, Convert.ToHexString(hasher.GetHashAndReset()));
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task CopyStreamAsync(Stream source, Stream destination, CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(StreamingBufferBytes);
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = await source.ReadAsync(buffer.AsMemory(0, StreamingBufferBytes), cancellationToken);
                if (read == 0)
                {
                    break;
                }

                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>
    /// Compresses content with Gzip and writes to .gz file.
    /// </summary>
    private async Task<long> CompressGzipAsync(
        CompressedSiteOwnership ownership,
        string filePath,
        SourceFingerprint source,
        CancellationToken ct)
    {
        var size = await ownership.PublishAsync(filePath + ".gz", source, async (outputStream, cancellationToken) =>
        {
            await using var inputStream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: StreamingBufferBytes,
                options: FileOptions.SequentialScan);
            await using var gzipStream = new GZipStream(outputStream, GzipLevel, leaveOpen: true);
            await CopyStreamAsync(inputStream, gzipStream, cancellationToken);
            await gzipStream.FlushAsync(cancellationToken);
        }, ct);
        LogCompressedFile(logger, "Gzip", filePath, source.Length, size);
        return size;
    }

    /// <summary>
    /// Compresses content with Brotli and writes to .br file.
    /// </summary>
    private async Task<long> CompressBrotliAsync(
        CompressedSiteOwnership ownership,
        string filePath,
        SourceFingerprint source,
        CancellationToken ct)
    {
        var size = await ownership.PublishAsync(filePath + ".br", source, async (outputStream, cancellationToken) =>
        {
            await using var inputStream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                bufferSize: StreamingBufferBytes,
                options: FileOptions.SequentialScan);
            await using var brotliStream = new BrotliStream(outputStream, CompressionLevel.SmallestSize, leaveOpen: true);
            await CopyStreamAsync(inputStream, brotliStream, cancellationToken);
            await brotliStream.FlushAsync(cancellationToken);
        }, ct);
        LogCompressedFile(logger, "Brotli", filePath, source.Length, size);
        return size;
    }

    /// <summary>
    /// Formats a byte size to human-readable string.
    /// </summary>
    public static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => string.Format(CultureInfo.InvariantCulture, "{0} B", bytes),
        < 1024 * 1024 => string.Format(CultureInfo.InvariantCulture, "{0:0.#} KB", bytes / 1024.0),
        _ => string.Format(CultureInfo.InvariantCulture, "{0:0.##} MB", bytes / (1024.0 * 1024.0))
    };

    #region Logging

    [LoggerMessage(Level = LogLevel.Debug, Message = "No compressible files found in {OutputPath}")]
    private static partial void LogNoFilesFound(ILogger logger, string outputPath);

    [LoggerMessage(Level = LogLevel.Information, Message = "Found {Count} compressible files in {OutputPath}")]
    private static partial void LogFoundFiles(ILogger logger, int count, string outputPath);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipped small file: {FilePath} ({Size} bytes)")]
    private static partial void LogSkippedSmallFile(ILogger logger, string filePath, long size);

    [LoggerMessage(Level = LogLevel.Debug, Message = "{Format}: {FilePath} ({OriginalSize} → {CompressedSize})")]
    private static partial void LogCompressedFile(ILogger logger, string format, string filePath, long originalSize, long compressedSize);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Unchanged: {FilePath} (sidecars kept)")]
    private static partial void LogUnchangedFile(ILogger logger, string filePath);

    [LoggerMessage(Level = LogLevel.Information, Message = "Compression complete: {Count} compressed, {Unchanged} unchanged, {Skipped} skipped")]
    private static partial void LogCompressionComplete(ILogger logger, int count, int unchanged, int skipped);

    #endregion
}
