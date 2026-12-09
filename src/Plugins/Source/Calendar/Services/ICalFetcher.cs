using System.Globalization;

using Spectara.Revela.Sdk.Validation;

namespace Spectara.Revela.Plugins.Source.Calendar.Services;

/// <summary>
/// Fetches iCal feeds via HTTP and saves them to the source directory.
/// </summary>
internal sealed partial class ICalFetcher(
    HttpClient httpClient,
    ILogger<ICalFetcher> logger)
{
    internal const long MaxFeedBytes = 10 * 1024 * 1024;

    /// <summary>
    /// Downloads the feed at <paramref name="url"/> to <paramref name="outputPath"/> below <paramref name="sourceDirectory"/>.
    /// </summary>
    /// <remarks>
    /// <paramref name="sourceDirectory"/> is the trust boundary: links below it are rejected,
    /// links in its ancestors are allowed.
    /// </remarks>
    public async Task<long> FetchAsync(string url, string sourceDirectory, string outputPath, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !UrlSafety.IsSafeOutboundUrl(uri, allowHttp: true))
        {
            throw new InvalidOperationException(
                "The configured iCal URL is not a safe outbound target. " +
                "URLs must use http(s) and not point to loopback, private, or link-local addresses.");
        }

        LogFetchingHost(uri.Host);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(httpClient.Timeout);
        using var response = await GetResponseAsync(uri, timeout.Token);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxFeedBytes)
        {
            throw FeedTooLarge(uri.Host);
        }

        var destination = Path.GetFullPath(outputPath);
        var destinationDirectory = Path.GetDirectoryName(destination) ?? throw new InvalidOperationException("The calendar output directory could not be determined.");
        timeout.Token.ThrowIfCancellationRequested();
        ValidateNoReparsePoints(sourceDirectory, destinationDirectory);
        Directory.CreateDirectory(destinationDirectory);

        var temporaryPath = Path.Combine(destinationDirectory, $".{Path.GetFileName(destination)}.{Guid.NewGuid():N}.tmp");
        ValidateAtomicTarget(sourceDirectory, destination, temporaryPath);

        try
        {
            long bytesWritten;
            await using (var fileStream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous))
            {
                await using var limitedStream = new SizeLimitedWriteStream(fileStream, MaxFeedBytes);
                try
                {
                    await response.Content.CopyToAsync(limitedStream, timeout.Token);
                }
                catch (Exception ex) when (limitedStream.LimitExceeded && ex is not OperationCanceledException)
                {
                    throw FeedTooLarge(uri.Host);
                }

                bytesWritten = fileStream.Length;
            }

            timeout.Token.ThrowIfCancellationRequested();
            ValidateAtomicTarget(sourceDirectory, destination, temporaryPath);
            File.Move(temporaryPath, destination, overwrite: true);
            LogFetched(outputPath, bytesWritten);
            return bytesWritten;
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                try
                {
                    File.Delete(temporaryPath);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    LogTemporaryCleanupFailed();
                }
            }
        }
    }

    private async Task<HttpResponseMessage> GetResponseAsync(Uri uri, CancellationToken cancellationToken)
    {
        for (var redirects = 0; ; redirects++)
        {
            var response = await httpClient.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308))
            {
                return response;
            }

            using (response)
            {
                Uri? location;
                try
                {
                    location = response.Headers.Location;
                }
                catch (FormatException)
                {
                    throw new HttpRequestException("Calendar redirect contains an invalid location.");
                }

                if (redirects >= 5 || location is null || !Uri.TryCreate(uri, location, out var next) ||
                    !UrlSafety.IsSafeOutboundUrl(next, allowHttp: true) ||
                    (uri.Scheme == Uri.UriSchemeHttps && next.Scheme != Uri.UriSchemeHttps))
                {
                    throw new HttpRequestException("Calendar redirect is unsafe, invalid, or exceeds the redirect limit.");
                }

                uri = next;
            }
        }
    }

    private static void ValidateAtomicTarget(string sourceDirectory, string destinationPath, string temporaryPath)
    {
        var destinationFull = Path.GetFullPath(destinationPath);
        var temporaryFull = Path.GetFullPath(temporaryPath);

        var destinationDirectory = Path.GetDirectoryName(destinationFull) ?? throw new InvalidOperationException("The calendar output directory could not be determined.");
        var temporaryDirectory = Path.GetDirectoryName(temporaryFull) ?? throw new InvalidOperationException("The calendar temporary file directory could not be determined.");

        if (!string.Equals(
                temporaryDirectory,
                destinationDirectory,
                OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                    ? StringComparison.OrdinalIgnoreCase
                    : StringComparison.Ordinal))
        {
            throw new InvalidOperationException("Calendar download temporary files must stay beside their destination.");
        }

        ValidateNoReparsePoints(sourceDirectory, destinationFull);
        ValidateNoReparsePoints(sourceDirectory, temporaryFull);

        if (Directory.Exists(destinationFull))
        {
            throw new InvalidOperationException("Calendar destination must be a file path, not a directory.");
        }
    }

    private static void ValidateNoReparsePoints(string sourceDirectory, string path)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(sourceDirectory));
        var candidate = Path.GetFullPath(path);
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        while (!string.Equals(candidate, root, comparison))
        {
            var attributes = GetPathAttributes(candidate);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new InvalidOperationException("Calendar output paths cannot contain reparse points or links.");
            }

            var parent = Path.GetDirectoryName(candidate);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, candidate, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Calendar output must remain under the source directory.");
            }

            candidate = parent;
        }
    }

    private static FileAttributes GetPathAttributes(string path)
    {
        try
        {
            return File.GetAttributes(path);
        }
        catch (Exception exception) when (exception is DirectoryNotFoundException or FileNotFoundException)
        {
            return 0;
        }
    }

    private HttpRequestException FeedTooLarge(string host)
    {
        LogFeedTooLarge(host, MaxFeedBytes);
        return new HttpRequestException(
            HttpRequestError.ConfigurationLimitExceeded,
            string.Create(CultureInfo.InvariantCulture, $"The iCal feed exceeds the {MaxFeedBytes / (1024 * 1024)} MB size limit; the download was aborted."));
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Fetching iCal feed from {Host}")]
    private partial void LogFetchingHost(string host);

    [LoggerMessage(Level = LogLevel.Warning, Message = "iCal feed from {Host} exceeds the size limit of {LimitBytes} bytes; download aborted and the previous file retained")]
    private partial void LogFeedTooLarge(string host, long limitBytes);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Saved iCal feed to {Path} ({Bytes} bytes)")]
    private partial void LogFetched(string path, long bytes);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remove temporary calendar download. The previous output file was retained; inspect temporary files in its directory.")]
    private partial void LogTemporaryCleanupFailed();

    private sealed class SizeLimitedWriteStream(Stream inner, long maxBytes) : Stream
    {
        private long written;

        public bool LimitExceeded { get; private set; }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            Reserve(buffer.Length);
            inner.Write(buffer);
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reserve(buffer.Length);
            return inner.WriteAsync(buffer, cancellationToken);
        }

        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        private void Reserve(int count)
        {
            if (written + count > maxBytes)
            {
                LimitExceeded = true;
                throw new IOException("Size limit exceeded.");
            }

            written += count;
        }
    }
}
