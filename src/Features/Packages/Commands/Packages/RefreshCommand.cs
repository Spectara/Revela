using System.CommandLine;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using NuGet.Packaging;
using Spectara.Revela.Core.Helpers;
using Spectara.Revela.Core.Models;
using Spectara.Revela.Core.Services;
using Spectara.Revela.Sdk;
using Spectara.Revela.Sdk.Output;
using Spectre.Console;

namespace Spectara.Revela.Features.Packages.Commands.Packages;

/// <summary>
/// Command to refresh the local package index from all feeds.
/// </summary>
/// <remarks>
/// Scans all configured feeds (bundled, nuget.org, custom) and creates
/// a local index at {ConfigDirectory}/packages.json for offline search capability.
/// </remarks>
internal sealed partial class RefreshCommand(
    ILogger<RefreshCommand> logger,
    INuGetSourceManager nugetSourceManager,
    IPackageIndexService packageIndexService,
    HttpClient httpClient,
    TimeProvider timeProvider)
{
    /// <summary>
    /// Creates the CLI command.
    /// </summary>
    public Command Create()
    {
        var command = new Command("refresh", "Update local package index from all feeds");

        command.SetAction(async (_, cancellationToken) =>
            await RefreshAsync(cancellationToken));

        return command;
    }

    /// <summary>
    /// Refreshes the local package index from all configured feeds.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Exit code (0 = success).</returns>
    public async Task<int> RefreshAsync(CancellationToken cancellationToken = default) =>
        await RefreshCoreAsync(allowBundledFallback: false, cancellationToken) is null ? 1 : 0;

    /// <summary>
    /// Discovers packages for setup. If remote scans fail, bundled packages can be used for
    /// this invocation without replacing the complete index.
    /// </summary>
    internal Task<RefreshResult?> RefreshForSetupAsync(CancellationToken cancellationToken = default) =>
        RefreshCoreAsync(allowBundledFallback: true, cancellationToken);

    internal sealed record RefreshResult(IReadOnlyList<PackageIndexEntry> Packages, NuGetSource? BundledSource = null);

    private async Task<RefreshResult?> RefreshCoreAsync(
        bool allowBundledFallback,
        CancellationToken cancellationToken = default)
    {
        try
        {
            LogRefreshingIndex(logger);

            var sources = await nugetSourceManager.GetAllSourcesWithLocationAsync(cancellationToken);
            var packages = new List<PackageIndexEntry>();
            var failedSources = new List<(string Name, string Location)>();
            RefreshResult? bundled = null;

            await AnsiConsole.Progress()
                .AutoClear(false)
                .Columns(
                    new TaskDescriptionColumn(),
                    new ProgressBarColumn(),
                    new PercentageColumn(),
                    new SpinnerColumn())
                .StartAsync(async ctx =>
                {
                    var task = ctx.AddTask("[cyan]Scanning feeds[/]", maxValue: sources.Count);

                    foreach (var (source, location) in sources)
                    {
                        task.Description = $"[cyan]Scanning[/] {Markup.Escape(source.Name)}";

                        try
                        {
                            var sourcePackages = await ScanSourceAsync(source, location, httpClient, logger, cancellationToken);
                            packages.AddRange(sourcePackages);
                            if (allowBundledFallback && location is "bundled")
                            {
                                bundled = new RefreshResult(sourcePackages, source);
                            }

                            LogScannedSource(logger, source.Name, sourcePackages.Count);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException
                            || (allowBundledFallback && location is not ("local" or "bundled")
                                && ex.InnerException is TimeoutException && !cancellationToken.IsCancellationRequested))
                        {
                            LogScanFailed(logger, source.Name, ex.GetType().Name);
                            failedSources.Add((source.Name, location));
                        }

                        task.Increment(1);
                    }
                });

            if (failedSources.Count > 0)
            {
                AnsiConsole.WriteLine();
                var failedNames = Markup.Escape(string.Join(", ", failedSources.Select(source => source.Name)));
                if (bundled is not null
                    && failedSources.All(source => source.Location is not ("local" or "bundled")))
                {
                    var setupPackages = GetUniquePackages(bundled.Packages.Where(package =>
                        package.Types.Contains(PackageIds.ThemePackageType, StringComparer.OrdinalIgnoreCase)
                        || package.Types.Contains(PackageIds.PluginPackageType, StringComparer.OrdinalIgnoreCase)));
                    if (setupPackages.Count > 0)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        AnsiConsole.MarkupLine(
                            $"{OutputMarkers.Warning} Using only bundled packages for setup; the previous complete index was preserved. Failed source(s): [cyan]{failedNames}[/].");
                        return bundled with { Packages = setupPackages };
                    }
                }

                AnsiConsole.MarkupLine(
                    $"{OutputMarkers.Error} Package refresh failed; the previous complete index was preserved. Failed source(s): [cyan]{failedNames}[/].");
                return null;
            }

            var uniquePackages = GetUniquePackages(packages);

            // Save index
            var index = new PackageIndex
            {
                LastUpdated = timeProvider.GetUtcNow().UtcDateTime,
                Packages = uniquePackages
            };

            await packageIndexService.SaveIndexAsync(index, cancellationToken);

            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine($"{OutputMarkers.Success} Indexed [cyan]{uniquePackages.Count}[/] packages from [cyan]{sources.Count}[/] sources");
            AnsiConsole.MarkupLine($"  Cache: [dim]{Markup.Escape(packageIndexService.IndexFilePath)}[/]");

            return new RefreshResult(uniquePackages);
        }
        catch (OperationCanceledException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
        catch (Exception ex)
        {
            LogRefreshFailed(logger, ex.GetType().Name);
            ErrorPanels.ShowError(
                "Failed to refresh package index.",
                Markup.Escape(UrlRedaction.RedactText(ex.Message)));
            return null;
        }
    }

    // Keep the first (highest-priority) source for packages found in multiple feeds.
    private static List<PackageIndexEntry> GetUniquePackages(IEnumerable<PackageIndexEntry> packages) =>
        [.. packages.GroupBy(p => p.Id).Select(g => g.First()).OrderBy(p => p.Id)];

    internal static async Task<List<PackageIndexEntry>> ScanSourceAsync(
        NuGetSource source,
        string location,
        HttpClient httpClient,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var packages = new List<PackageIndexEntry>();

        if (location is "local" or "bundled")
        {
            // Local folder - scan .nupkg files directly
            if (!Directory.Exists(source.Url))
            {
                throw new DirectoryNotFoundException($"Package source folder '{source.Url}' does not exist.");
            }

            foreach (var nupkgPath in Directory.GetFiles(source.Url, "*.nupkg"))
            {
                try
                {
                    var archive = await ZipFile.OpenReadAsync(nupkgPath, cancellationToken);
                    await using (archive)
                    {
                        var nuspecEntry = archive.Entries.FirstOrDefault(e =>
                            e.Name.EndsWith(".nuspec", StringComparison.OrdinalIgnoreCase));

                        if (nuspecEntry is not null)
                        {
                            var stream = await nuspecEntry.OpenAsync(cancellationToken);
                            await using (stream)
                            {
                                var reader = new NuspecReader(stream);

                                // Explicitly configured local/bundled folders are trusted by prefix only
                                var packageId = reader.GetId();
                                if (!PackageTrustPolicy.IsOfficialPackageId(packageId))
                                {
                                    LogIgnoredForeignPackage(logger, packageId, source.Name);
                                    continue;
                                }

                                // Read real PackageTypes from .nuspec
                                var packageTypes = reader.GetPackageTypes()
                                    .Select(pt => pt.Name)
                                    .ToList();

                                // Fallback to inference if no types defined
                                if (packageTypes.Count == 0)
                                {
                                    packageTypes = [.. PackageIds.InferPackageTypes(packageId)];
                                }

                                packages.Add(new PackageIndexEntry
                                {
                                    Id = reader.GetId(),
                                    Version = reader.GetVersion().ToNormalizedString(),
                                    Description = reader.GetDescription() ?? "",
                                    Authors = reader.GetAuthors(),
                                    Source = source.Name,
                                    Types = packageTypes
                                });
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch
                {
                    // Skip invalid .nupkg files
                }
            }
        }
        else
        {
            if (!PackageTrustPolicy.IsAllowedSource(source.Url))
            {
                LogInsecureSourceSkipped(logger, source.Name, UrlRedaction.Redact(source.Url));
                throw new InvalidOperationException($"Package source '{source.Name}' is not a safe transport destination.");
            }

            if (!Uri.TryCreate(source.Url, UriKind.Absolute, out var serviceIndexUrl)
                || serviceIndexUrl.UserInfo.Length > 0)
            {
                throw new InvalidOperationException($"Package source '{source.Name}' is not an absolute NuGet service index.");
            }

            // Step 1: Get service index to find search endpoint
            var serviceIndex = await GetJsonWithRedirectsAsync(
                httpClient,
                serviceIndexUrl,
                serviceIndexUrl,
                NuGetSearchJsonContext.Default.NuGetServiceIndex,
                cancellationToken);

            var searchEndpoint = serviceIndex?.Resources?
                .FirstOrDefault(r => r.Type?.StartsWith("SearchQueryService", StringComparison.Ordinal) == true)
                ?.Id;

            if (string.IsNullOrEmpty(searchEndpoint)
                || !Uri.TryCreate(serviceIndexUrl, searchEndpoint, out var searchUri)
                || !IsTrustedFeedDestination(serviceIndexUrl, searchUri))
            {
                throw new InvalidOperationException($"Package source '{source.Name}' did not provide a trusted search endpoint.");
            }

            // Step 2: Search for Revela packages
            var searchUrl = new Uri($"{searchUri.AbsoluteUri.TrimEnd('/')}?q=Spectara.Revela&skip=0&take=100&prerelease=false&semVerLevel=2.0.0");
            var response = await GetJsonWithRedirectsAsync(
                httpClient,
                searchUrl,
                serviceIndexUrl,
                NuGetSearchJsonContext.Default.NuGetSearchResponse,
                cancellationToken);

            if (response?.Data is not null)
            {
                foreach (var result in response.Data)
                {
                    // Full-text search matches foreign IDs too; only the reserved,
                    // nuget.org-verified Spectara.Revela.* namespace is indexed.
                    if (!PackageTrustPolicy.IsOfficialPackageId(result.Id))
                    {
                        LogIgnoredForeignPackage(logger, result.Id ?? "", source.Name);
                        continue;
                    }

                    if (!result.Verified)
                    {
                        LogIgnoredUnverifiedPackage(logger, result.Id!, source.Name);
                        continue;
                    }

                    // Extract packageTypes from response
                    var packageTypes = result.PackageTypes?
                        .Where(pt => !string.IsNullOrEmpty(pt.Name))
                        .Select(pt => pt.Name!)
                        .ToList() ?? [];

                    // Fallback to inference if no types in response
                    if (packageTypes.Count == 0)
                    {
                        packageTypes = [.. PackageIds.InferPackageTypes(result.Id ?? "")];
                    }

                    packages.Add(new PackageIndexEntry
                    {
                        Id = result.Id ?? "",
                        Version = result.Version ?? "",
                        Description = result.Description ?? "",
                        Authors = result.Authors ?? "",
                        Source = source.Name,
                        Types = packageTypes
                    });
                }
            }
            else
            {
                throw new InvalidDataException($"Package source '{source.Name}' returned an invalid search response.");
            }
        }

        return packages;
    }

    private static async Task<T?> GetJsonWithRedirectsAsync<T>(
        HttpClient httpClient,
        Uri requestUri,
        Uri trustedFeed,
        JsonTypeInfo<T> jsonTypeInfo,
        CancellationToken cancellationToken)
    {
        var current = requestUri;
        for (var redirect = 0; redirect <= 5; redirect++)
        {
            if (!IsTrustedFeedDestination(trustedFeed, current))
            {
                throw new HttpRequestException($"Refusing an untrusted NuGet request destination: {UrlRedaction.Redact(current.AbsoluteUri)}");
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            using var response = await httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (response.StatusCode is HttpStatusCode.MovedPermanently
                or HttpStatusCode.Found
                or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect
                or HttpStatusCode.PermanentRedirect)
            {
                var location = response.Headers.Location;
                if (location is null
                    || !Uri.TryCreate(current, location, out var redirected)
                    || redirected.UserInfo.Length > 0
                    || !IsTrustedFeedDestination(trustedFeed, redirected))
                {
                    throw new HttpRequestException($"Refusing an untrusted NuGet redirect from {UrlRedaction.Redact(current.AbsoluteUri)}");
                }

                current = redirected;
                continue;
            }

            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            return await JsonSerializer.DeserializeAsync(stream, jsonTypeInfo, cancellationToken);
        }

        throw new HttpRequestException("NuGet search redirect limit exceeded.");
    }

    internal static bool IsTrustedFeedDestination(Uri feed, Uri destination)
    {
        if (!PackageTrustPolicy.IsAllowedSource(destination)
            || destination.UserInfo.Length > 0
            || (!feed.IdnHost.Equals(destination.IdnHost, StringComparison.OrdinalIgnoreCase)
                && !IsNuGetOrgDestination(feed, destination)))
        {
            return false;
        }

        return feed.Scheme.Equals(destination.Scheme, StringComparison.OrdinalIgnoreCase)
            && feed.Port == destination.Port
            && (destination.Scheme != Uri.UriSchemeHttp || destination.IsLoopback);
    }

    private static bool IsNuGetOrgDestination(Uri feed, Uri destination) =>
        IsNuGetOrgHost(feed.IdnHost)
        && IsNuGetOrgHost(destination.IdnHost)
        && feed.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.Ordinal)
        && destination.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.Ordinal);

    private static bool IsNuGetOrgHost(string host) =>
        host.Equals("nuget.org", StringComparison.OrdinalIgnoreCase)
        || host.EndsWith(".nuget.org", StringComparison.OrdinalIgnoreCase);

    [LoggerMessage(Level = LogLevel.Information, Message = "Refreshing package index")]
    private static partial void LogRefreshingIndex(ILogger logger);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Scanned source {SourceName}: {PackageCount} packages")]
    private static partial void LogScannedSource(ILogger logger, string sourceName, int packageCount);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to scan source {SourceName} ({ErrorType})")]
    private static partial void LogScanFailed(ILogger logger, string sourceName, string errorType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to refresh package index ({ErrorType})")]
    private static partial void LogRefreshFailed(ILogger logger, string errorType);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Ignoring package {PackageId} from source {SourceName}: not an official Spectara.Revela.* package")]
    private static partial void LogIgnoredForeignPackage(ILogger logger, string packageId, string sourceName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ignoring package {PackageId} from source {SourceName}: remote search result is not marked as verified")]
    private static partial void LogIgnoredUnverifiedPackage(ILogger logger, string packageId, string sourceName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping insecure package source {SourceName} ({SourceUrl}): use https:// or a local folder")]
    private static partial void LogInsecureSourceSkipped(ILogger logger, string sourceName, string sourceUrl);
}

// DTOs for NuGet V3 API
// See: https://learn.microsoft.com/en-us/nuget/api/overview

/// <summary>
/// NuGet V3 Service Index (index.json)
/// See: https://learn.microsoft.com/en-us/nuget/api/service-index
/// </summary>
internal sealed class NuGetServiceIndex
{
    [JsonPropertyName("version")]
    public string? Version { get; init; }

    [JsonPropertyName("resources")]
    public List<NuGetServiceResource>? Resources { get; init; }
}

internal sealed class NuGetServiceResource
{
    [JsonPropertyName("@id")]
    public string? Id { get; init; }

    [JsonPropertyName("@type")]
    public string? Type { get; init; }
}

/// <summary>
/// NuGet Search API Response (SearchQueryService/3.5.0)
/// See: https://learn.microsoft.com/en-us/nuget/api/search-query-service-resource
/// </summary>
internal sealed class NuGetSearchResponse
{
    [JsonPropertyName("totalHits")]
    public int TotalHits { get; init; }

    [JsonPropertyName("data")]
    public List<NuGetSearchResult>? Data { get; init; }
}

internal sealed class NuGetSearchResult
{
    [JsonPropertyName("id")]
    public string? Id { get; init; }

    [JsonPropertyName("version")]
    public string? Version { get; init; }

    [JsonPropertyName("description")]
    public string? Description { get; init; }

    /// <summary>
    /// Package authors. nuget.org returns a JSON array, other feeds may return a string.
    /// </summary>
    [JsonPropertyName("authors")]
    [JsonConverter(typeof(NuGetAuthorsConverter))]
    public string? Authors { get; init; }

    /// <summary>
    /// Whether the package ID is covered by a verified reserved prefix (nuget.org).
    /// </summary>
    [JsonPropertyName("verified")]
    public bool Verified { get; init; }

    [JsonPropertyName("packageTypes")]
    public List<NuGetPackageType>? PackageTypes { get; init; }
}

internal sealed class NuGetPackageType
{
    [JsonPropertyName("name")]
    public string? Name { get; init; }
}

/// <summary>
/// Reads the search API <c>authors</c> field as a string or an array of strings (joined with ", ").
/// </summary>
internal sealed class NuGetAuthorsConverter : JsonConverter<string?>
{
    public override bool HandleNull => true;

    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType is JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType is JsonTokenType.String)
        {
            return reader.GetString();
        }

        if (reader.TokenType is not JsonTokenType.StartArray)
        {
            throw new JsonException($"Unexpected token {reader.TokenType} for package authors.");
        }

        var authors = new List<string>();
        while (reader.Read() && reader.TokenType is not JsonTokenType.EndArray)
        {
            if (reader.TokenType is JsonTokenType.String && reader.GetString() is { Length: > 0 } author)
            {
                authors.Add(author);
            }
            else
            {
                reader.Skip();
            }
        }

        return string.Join(", ", authors);
    }

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        if (value is null)
        {
            writer.WriteNullValue();
        }
        else
        {
            writer.WriteStringValue(value);
        }
    }
}

[JsonSerializable(typeof(NuGetServiceIndex))]
[JsonSerializable(typeof(NuGetSearchResponse))]
[JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
internal sealed partial class NuGetSearchJsonContext : JsonSerializerContext;
