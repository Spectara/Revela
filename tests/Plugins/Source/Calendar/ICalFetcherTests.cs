using System.Net;

using Microsoft.Extensions.Logging.Abstractions;

using Spectara.Revela.Plugins.Source.Calendar.Services;
using Spectara.Revela.Tests.Shared.Fixtures;

namespace Spectara.Revela.Tests.Plugins.Source.Calendar;

[TestClass]
[TestCategory("Unit")]
public sealed class ICalFetcherTests : IDisposable
{
    private const string SampleIcal = """
        BEGIN:VCALENDAR
        VERSION:2.0
        BEGIN:VEVENT
        DTSTART;VALUE=DATE:20260320
        DTEND;VALUE=DATE:20260322
        UID:test@example.com
        SUMMARY:Test booking
        END:VEVENT
        END:VCALENDAR
        """;

    private readonly string tempDir = Path.Combine(Path.GetTempPath(), $"revela-test-{Guid.NewGuid():N}");

    [TestMethod]
    public async Task FetchAsync_Success_WritesFile()
    {
        // Arrange
        using var handler = new MockHttpMessageHandler(SampleIcal, HttpStatusCode.OK);
        using var httpClient = new HttpClient(handler);
        var fetcher = new ICalFetcher(httpClient, NullLogger<ICalFetcher>.Instance);
        var outputPath = Path.Combine(tempDir, "test", "bookings.ics");

        // Act
        var bytes = await fetcher.FetchAsync("https://example.com/calendar.ics", tempDir, outputPath);

        // Assert
        Assert.IsTrue(File.Exists(outputPath));
        Assert.IsTrue(bytes > 0);
        var content = await File.ReadAllTextAsync(outputPath);
        Assert.IsTrue(content.Contains("BEGIN:VCALENDAR", StringComparison.Ordinal));
        Assert.IsTrue(content.Contains("DTSTART", StringComparison.Ordinal));
    }

    [TestMethod]
    public async Task FetchAsync_HttpError_ThrowsException()
    {
        // Arrange
        using var handler = new MockHttpMessageHandler("Not Found", HttpStatusCode.NotFound);
        using var httpClient = new HttpClient(handler);
        var fetcher = new ICalFetcher(httpClient, NullLogger<ICalFetcher>.Instance);
        var outputPath = Path.Combine(tempDir, "should-not-exist.ics");

        // Act & Assert
        await Assert.ThrowsExactlyAsync<HttpRequestException>(
            () => fetcher.FetchAsync("https://example.com/missing.ics", tempDir, outputPath));

        Assert.IsFalse(File.Exists(outputPath));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task FetchAsync_InterruptedBody_PreservesExistingFileAndRemovesTemporaryFile(bool cancel)
    {
        Directory.CreateDirectory(tempDir);
        var outputPath = Path.Combine(tempDir, "bookings.ics");
        await File.WriteAllTextAsync(outputPath, SampleIcal);
        using var handler = new InterruptedBodyHandler(cancel);
        using var client = new HttpClient(handler);
        var fetcher = new ICalFetcher(client, NullLogger<ICalFetcher>.Instance);

        if (cancel)
        {
            await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => fetcher.FetchAsync("https://example.com/calendar.ics", tempDir, outputPath));
        }
        else
        {
            await Assert.ThrowsExactlyAsync<HttpRequestException>(() => fetcher.FetchAsync("https://example.com/calendar.ics", tempDir, outputPath));
        }

        Assert.AreEqual(SampleIcal, await File.ReadAllTextAsync(outputPath));
        Assert.HasCount(1, Directory.GetFiles(tempDir));
    }

    [TestMethod]
    public async Task FetchAsync_Success_ReplacesExistingFileWithoutSidecars()
    {
        Directory.CreateDirectory(tempDir);
        var outputPath = Path.Combine(tempDir, "bookings.ics");
        await File.WriteAllTextAsync(outputPath, "previous data");
        using var handler = new MockHttpMessageHandler(SampleIcal, HttpStatusCode.OK);
        using var client = new HttpClient(handler);

        var length = await new ICalFetcher(client, NullLogger<ICalFetcher>.Instance).FetchAsync("https://example.com/calendar.ics", tempDir, outputPath);

        Assert.AreEqual(SampleIcal, await File.ReadAllTextAsync(outputPath));
        Assert.AreEqual(new FileInfo(outputPath).Length, length);
        Assert.HasCount(1, Directory.GetFiles(tempDir));
    }

    [TestMethod]
    public async Task FetchAsync_UnsafeAddress_DoesNotExposeCredential()
    {
        using var handler = new MockHttpMessageHandler(SampleIcal, HttpStatusCode.OK);
        using var client = new HttpClient(handler);

        var exception = await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
            new ICalFetcher(client, NullLogger<ICalFetcher>.Instance).FetchAsync("http://127.0.0.1/private-token", tempDir, Path.Combine(tempDir, "bookings.ics")));

        Assert.DoesNotContain("private-token", exception.Message, StringComparison.Ordinal);
        Assert.IsFalse(Directory.Exists(tempDir));
    }

    [TestMethod]
    [DataRow("http://127.0.0.1/private-token")]
    [DataRow("http://example.com/private-token")]
    [DataRow("https://169.254.169.254/private-token")]
    public async Task FetchAsync_UnsafeRedirect_DoesNotRequestTargetOrReplaceFile(string target)
    {
        Directory.CreateDirectory(tempDir);
        var outputPath = Path.Combine(tempDir, "bookings.ics");
        await File.WriteAllTextAsync(outputPath, SampleIcal);
        using var handler = new RedirectHandler(target);
        using var client = new HttpClient(handler);

        var error = await Assert.ThrowsExactlyAsync<HttpRequestException>(() =>
            new ICalFetcher(client, NullLogger<ICalFetcher>.Instance).FetchAsync("https://example.com/calendar.ics", tempDir, outputPath));

        Assert.HasCount(1, handler.Requests);
        Assert.DoesNotContain("private-token", error.Message, StringComparison.Ordinal);
        Assert.AreEqual(SampleIcal, await File.ReadAllTextAsync(outputPath));
        Assert.HasCount(1, Directory.GetFiles(tempDir));
    }

    [TestMethod]
    public async Task FetchAsync_CallerCancelsDuringBody_PreservesExistingFile()
    {
        Directory.CreateDirectory(tempDir);
        var outputPath = Path.Combine(tempDir, "bookings.ics");
        await File.WriteAllTextAsync(outputPath, SampleIcal);
        using var cancellation = new CancellationTokenSource();
        using var handler = new CancelingBodyHandler(cancellation);
        using var client = new HttpClient(handler);

        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() =>
            new ICalFetcher(client, NullLogger<ICalFetcher>.Instance).FetchAsync("https://example.com/calendar.ics", tempDir, outputPath, cancellation.Token));

        Assert.AreEqual(SampleIcal, await File.ReadAllTextAsync(outputPath));
        Assert.HasCount(1, Directory.GetFiles(tempDir));
        Assert.IsTrue(handler.Content.TokenObserved);
    }

    [TestMethod]
    public async Task FetchAsync_RelativeRedirect_ResolvesAndDownloads()
    {
        using var handler = new RedirectHandler("/calendar-final.ics");
        using var client = new HttpClient(handler);
        var outputPath = Path.Combine(tempDir, "bookings.ics");

        await new ICalFetcher(client, NullLogger<ICalFetcher>.Instance).FetchAsync("https://example.com/start", tempDir, outputPath);

        Assert.HasCount(2, handler.Requests);
        Assert.AreEqual(new Uri("https://example.com/calendar-final.ics"), handler.Requests[1]);
        Assert.AreEqual(SampleIcal, await File.ReadAllTextAsync(outputPath));
    }

    [TestMethod]
    public async Task FetchAsync_RedirectLoop_IsBounded()
    {
        using var handler = new RedirectHandler("/loop", repeat: true);
        using var client = new HttpClient(handler);

        await Assert.ThrowsExactlyAsync<HttpRequestException>(() =>
            new ICalFetcher(client, NullLogger<ICalFetcher>.Instance).FetchAsync("https://example.com/start", tempDir, Path.Combine(tempDir, "bookings.ics")));

        Assert.HasCount(6, handler.Requests);
        Assert.IsFalse(Directory.Exists(tempDir));
    }

    [TestMethod]
    public async Task FetchAsync_CancellationAndCleanupFailure_PreservesCancellation()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Inconclusive("Windows read-only file deletion semantics are required for this cleanup failure fixture.");
        }

        Directory.CreateDirectory(tempDir);
        var outputPath = Path.Combine(tempDir, "bookings.ics");
        await File.WriteAllTextAsync(outputPath, SampleIcal);
        using var cancellation = new CancellationTokenSource();
        using var handler = new CancelingBodyHandler(cancellation, readOnlyTempFileDirectory: tempDir);
        using var client = new HttpClient(handler);
        try
        {
            await Assert.ThrowsExactlyAsync<OperationCanceledException>(() =>
                new ICalFetcher(client, NullLogger<ICalFetcher>.Instance).FetchAsync("https://example.com/calendar.ics", tempDir, outputPath, cancellation.Token));

            Assert.AreEqual(SampleIcal, await File.ReadAllTextAsync(outputPath));
            Assert.HasCount(1, Directory.GetFiles(tempDir, "*.tmp"));
        }
        finally
        {
            foreach (var file in Directory.GetFiles(tempDir, "*.tmp"))
            {
                File.SetAttributes(file, FileAttributes.Normal);
                File.Delete(file);
            }
        }
    }

    [TestMethod]
    public async Task FetchAsync_BodyDeadlineExpires_PreservesExistingFile()
    {
        Directory.CreateDirectory(tempDir);
        var outputPath = Path.Combine(tempDir, "bookings.ics");
        await File.WriteAllTextAsync(outputPath, SampleIcal);
        using var handler = new StalledBodyHandler();
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromMilliseconds(100) };

        await Assert.ThrowsExactlyAsync<TaskCanceledException>(() =>
            new ICalFetcher(client, NullLogger<ICalFetcher>.Instance).FetchAsync("https://example.com/calendar.ics", tempDir, outputPath));

        Assert.IsTrue(handler.Content.Started);
        Assert.AreEqual(SampleIcal, await File.ReadAllTextAsync(outputPath));
        Assert.HasCount(1, Directory.GetFiles(tempDir));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("http://[private-token")]
    public async Task FetchAsync_InvalidRedirectLocation_FailsWithoutExposingValue(string? location)
    {
        using var handler = new InvalidRedirectHandler(location);
        using var client = new HttpClient(handler);

        var error = await Assert.ThrowsExactlyAsync<HttpRequestException>(() =>
            new ICalFetcher(client, NullLogger<ICalFetcher>.Instance).FetchAsync("https://example.com/start", tempDir, Path.Combine(tempDir, "bookings.ics")));

        Assert.DoesNotContain("private-token", error.ToString(), StringComparison.Ordinal);
        Assert.IsFalse(Directory.Exists(tempDir));
    }

    [TestMethod]
    public async Task FetchAsync_BodyExceedsLimitWithoutContentLength_FailsAndPreservesExistingFile()
    {
        Directory.CreateDirectory(tempDir);
        var outputPath = Path.Combine(tempDir, "bookings.ics");
        await File.WriteAllTextAsync(outputPath, SampleIcal);
        var content = new ChunkedContent(ICalFetcher.MaxFeedBytes + 1, reportLength: false);
        using var handler = new ContentHandler(content);
        using var client = new HttpClient(handler);

        var error = await Assert.ThrowsExactlyAsync<HttpRequestException>(() =>
            new ICalFetcher(client, NullLogger<ICalFetcher>.Instance).FetchAsync("https://example.com/calendar.ics", tempDir, outputPath));

        Assert.AreEqual(HttpRequestError.ConfigurationLimitExceeded, error.HttpRequestError);
        Assert.Contains("10 MB", error.Message);
        Assert.AreEqual(SampleIcal, await File.ReadAllTextAsync(outputPath));
        Assert.HasCount(1, Directory.GetFiles(tempDir));
    }

    [TestMethod]
    public async Task FetchAsync_ContentLengthExceedsLimit_FailsWithoutReadingBody()
    {
        var content = new ChunkedContent(ICalFetcher.MaxFeedBytes + 1, reportLength: true);
        using var handler = new ContentHandler(content);
        using var client = new HttpClient(handler);

        var error = await Assert.ThrowsExactlyAsync<HttpRequestException>(() =>
            new ICalFetcher(client, NullLogger<ICalFetcher>.Instance).FetchAsync("https://example.com/calendar.ics", tempDir, Path.Combine(tempDir, "bookings.ics")));

        Assert.AreEqual(HttpRequestError.ConfigurationLimitExceeded, error.HttpRequestError);
        Assert.AreEqual(0L, content.BytesWritten);
        Assert.IsFalse(Directory.Exists(tempDir));
    }

    [TestMethod]
    public async Task FetchAsync_BodyExactlyAtLimit_WritesFile()
    {
        var content = new ChunkedContent(ICalFetcher.MaxFeedBytes, reportLength: false);
        using var handler = new ContentHandler(content);
        using var client = new HttpClient(handler);
        var outputPath = Path.Combine(tempDir, "bookings.ics");

        var bytes = await new ICalFetcher(client, NullLogger<ICalFetcher>.Instance).FetchAsync("https://example.com/calendar.ics", tempDir, outputPath);

        Assert.AreEqual(ICalFetcher.MaxFeedBytes, bytes);
        Assert.AreEqual(ICalFetcher.MaxFeedBytes, new FileInfo(outputPath).Length);
    }

    [TestMethod]
    public async Task FetchAsync_CreatesDirectories()
    {
        // Arrange
        using var handler = new MockHttpMessageHandler(SampleIcal, HttpStatusCode.OK);
        using var httpClient = new HttpClient(handler);
        var fetcher = new ICalFetcher(httpClient, NullLogger<ICalFetcher>.Instance);
        var outputPath = Path.Combine(tempDir, "deep", "nested", "path", "bookings.ics");

        // Act
        await fetcher.FetchAsync("https://example.com/calendar.ics", tempDir, outputPath);

        // Assert
        Assert.IsTrue(File.Exists(outputPath));
    }

    [TestMethod]
    public async Task FetchAsync_SourceUnderLinkedAncestor_WritesFile()
    {
        var target = Path.Combine(tempDir, "target");
        Directory.CreateDirectory(target);
        var link = Path.Combine(tempDir, "linked-ancestor");
        DirectoryLinkTestHelper.Create(link, target);
        try
        {
            using var handler = new MockHttpMessageHandler(SampleIcal, HttpStatusCode.OK);
            using var client = new HttpClient(handler);
            var sourceDirectory = Path.Combine(link, "source");

            await new ICalFetcher(client, NullLogger<ICalFetcher>.Instance).FetchAsync(
                "https://example.com/calendar.ics", sourceDirectory, Path.Combine(sourceDirectory, "feeds", "bookings.ics"));

            Assert.IsTrue(File.Exists(Path.Combine(target, "source", "feeds", "bookings.ics")));
        }
        finally
        {
            DirectoryLinkTestHelper.Delete(link);
        }
    }

    [TestMethod]
    public async Task FetchAsync_LinkBelowSource_ThrowsWithoutWritingOutside()
    {
        var sourceDirectory = Path.Combine(tempDir, "source");
        var outside = Path.Combine(tempDir, "outside");
        Directory.CreateDirectory(sourceDirectory);
        Directory.CreateDirectory(outside);
        var link = Path.Combine(sourceDirectory, "feeds");
        DirectoryLinkTestHelper.Create(link, outside);
        try
        {
            using var handler = new MockHttpMessageHandler(SampleIcal, HttpStatusCode.OK);
            using var client = new HttpClient(handler);

            await Assert.ThrowsExactlyAsync<InvalidOperationException>(() =>
                new ICalFetcher(client, NullLogger<ICalFetcher>.Instance).FetchAsync(
                    "https://example.com/calendar.ics", sourceDirectory, Path.Combine(link, "bookings.ics")));

            Assert.IsEmpty(Directory.GetFileSystemEntries(outside));
        }
        finally
        {
            DirectoryLinkTestHelper.Delete(link);
        }
    }

    public void Dispose()
    {
        if (Directory.Exists(tempDir))
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// Simple mock handler that returns a fixed response.
    /// </summary>
    private sealed class MockHttpMessageHandler(string content, HttpStatusCode statusCode) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(content)
            });
    }

    private sealed class InterruptedBodyHandler(bool cancel) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new InterruptedContent(cancel) });
    }

    private sealed class RedirectHandler(string target, bool repeat = false) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            var response = new HttpResponseMessage(Requests.Count == 1 || repeat ? HttpStatusCode.Redirect : HttpStatusCode.OK)
            {
                Content = new StringContent(SampleIcal)
            };
            if (response.StatusCode == HttpStatusCode.Redirect)
            {
                response.Headers.Location = new Uri(target, UriKind.RelativeOrAbsolute);
            }

            return Task.FromResult(response);
        }
    }

    private sealed class InterruptedContent(bool cancel) : HttpContent
    {
        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            await stream.WriteAsync("partial download"u8.ToArray());
            if (cancel)
            {
                throw new OperationCanceledException();
            }

            throw new HttpRequestException("Download interrupted");
        }
    }

    private sealed class CancelingBodyHandler(CancellationTokenSource source, string? readOnlyTempFileDirectory = null) : HttpMessageHandler
    {
        public CancelingContent Content { get; } = new(source, readOnlyTempFileDirectory);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = Content });
    }

    private sealed class CancelingContent(CancellationTokenSource source, string? readOnlyTempFileDirectory) : HttpContent
    {
        public bool TokenObserved { get; private set; }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new InvalidOperationException("A cancellation token must be supplied.");

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            await stream.WriteAsync("partial"u8.ToArray(), cancellationToken);
            if (readOnlyTempFileDirectory is not null)
            {
                File.SetAttributes(Directory.GetFiles(readOnlyTempFileDirectory, "*.tmp").Single(), FileAttributes.ReadOnly);
            }

            await source.CancelAsync();
            TokenObserved = cancellationToken.IsCancellationRequested;
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private sealed class InvalidRedirectHandler(string? location) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = new HttpResponseMessage(HttpStatusCode.Redirect);
            if (location is not null)
            {
                response.Headers.TryAddWithoutValidation("Location", location);
            }

            return Task.FromResult(response);
        }
    }

    private sealed class StalledBodyHandler : HttpMessageHandler
    {
        public StalledContent Content { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = Content });
    }

    private sealed class ContentHandler(HttpContent content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
    }

    /// <summary>
    /// Streams <paramref name="length"/> bytes in 64 KB chunks, optionally without a Content-Length.
    /// </summary>
    private sealed class ChunkedContent(long length, bool reportLength) : HttpContent
    {
        public long BytesWritten { get; private set; }

        protected override bool TryComputeLength(out long computed)
        {
            computed = length;
            return reportLength;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            var chunk = new byte[64 * 1024];
            while (BytesWritten < length)
            {
                var size = (int)Math.Min(chunk.Length, length - BytesWritten);
                await stream.WriteAsync(chunk.AsMemory(0, size), cancellationToken);
                BytesWritten += size;
            }
        }
    }

    private sealed class StalledContent : HttpContent
    {
        public bool Started { get; private set; }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            throw new InvalidOperationException("A cancellation token must be supplied.");

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            await stream.WriteAsync("partial"u8.ToArray(), cancellationToken);
            Started = true;
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }
}
