using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Options;
using Spectara.Revela.Core.Helpers;
using Spectara.Revela.Core.Models;
using Spectara.Revela.Sdk;
using Spectara.Revela.Sdk.Configuration;
namespace Spectara.Revela.Core.Services;

/// <summary>
/// Manages NuGet package sources configuration
/// </summary>
/// <remarks>
/// <para>
/// Feeds are declared in <c>dependencies.feeds</c> of revela.json (global) or project.json
/// (local). Use <c>revela config feed add/remove/list</c> to manage global feeds.
/// </para>
/// <para>
/// Built-in sources (bundled <c>packages/</c> folder, nuget.org) are always available.
/// </para>
/// <para>
/// Relative folder paths are resolved relative to the file that declares them.
/// </para>
/// <para>
/// Feeds declared in project.json but not in revela.json come from a (possibly foreign)
/// project and are only returned as usable sources after <see cref="ApproveProjectFeeds"/>.
/// Provenance is determined by reading both files separately because the merged
/// configuration no longer knows which file declared a key.
/// </para>
/// </remarks>
public sealed partial class NuGetSourceManager(
    ILogger<NuGetSourceManager> logger,
    IOptionsMonitor<DependenciesConfig> dependenciesConfig,
    IOptions<ProjectEnvironment> projectEnvironment,
    IGlobalConfigManager globalConfigManager,
    IConfiguration configuration) : INuGetSourceManager
{
    private const string FeedsSection = DependenciesConfig.Section + ":feeds";
    private const string ProjectFileName = "project.json";

    private volatile bool projectFeedsApproved;

    /// <summary>
    /// Gets the default NuGet.org source
    /// </summary>
    public static NuGetSource DefaultSource => new()
    {
        Name = "nuget.org",
        Url = "https://api.nuget.org/v3/index.json",
        Enabled = true
    };

    /// <inheritdoc/>
    public string? ProjectConfigPath =>
        string.IsNullOrEmpty(projectEnvironment.Value.Path)
            ? null
            : Path.Combine(Path.GetFullPath(projectEnvironment.Value.Path), ProjectFileName);

    /// <inheritdoc/>
    public Task<List<NuGetSource>> LoadSourcesAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(BuildSourceList().Where(IsUsable).Select(s => s.Source).ToList());

    /// <inheritdoc/>
    public Task<List<(NuGetSource Source, string Location)>> GetAllSourcesWithLocationAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(BuildSourceList().Where(IsUsable).ToList());

    /// <inheritdoc/>
    public IReadOnlyList<NuGetSource> GetProjectFeeds() =>
        [.. BuildSourceList().Select(s => s.Source).Where(s => s.IsProjectFeed)];

    /// <inheritdoc/>
    public IReadOnlyList<NuGetSource> GetPendingProjectFeeds() =>
        projectFeedsApproved ? [] : GetProjectFeeds();

    /// <inheritdoc/>
    public void ApproveProjectFeeds() => projectFeedsApproved = true;

    private bool IsUsable((NuGetSource Source, string Location) source) =>
        !source.Source.IsProjectFeed || projectFeedsApproved;

    /// <summary>
    /// Builds the unified source list from bundled packages, built-in defaults, and user configuration.
    /// </summary>
    private List<(NuGetSource Source, string Location)> BuildSourceList()
    {
        List<(NuGetSource Source, string Location)> sources = [];

        // Bundled packages directory (offline-first, highest priority)
        var bundledDir = ConfigPathResolver.BundledPackagesDirectory;
        if (Directory.Exists(bundledDir))
        {
            LogUsingBundledPackages(bundledDir);
            sources.Add((new NuGetSource
            {
                Name = "bundled",
                Url = bundledDir,
                Enabled = true
            }, "bundled"));
        }

        // Built-in nuget.org
        sources.Add((DefaultSource, "built-in"));

        var globalDirectory = Path.GetDirectoryName(globalConfigManager.ConfigFilePath) ?? string.Empty;
        var projectPath = ProjectConfigPath;
        var projectDirectory = projectPath is null ? null : Path.GetDirectoryName(projectPath);
        var globalFeeds = ReadFeeds(globalConfigManager.ConfigFilePath) ?? [];
        var projectFeeds = projectPath is null ? [] : ReadFeeds(projectPath);

        // Merged feeds (revela.json → project.json → environment), read once per call
        foreach (var (name, url) in dependenciesConfig.CurrentValue.Feeds)
        {
            var origin = GetFeedOrigin(name, url, globalFeeds, projectFeeds);
            var declaredByProject = origin is FeedOrigin.Project;

            var resolvedUrl = declaredByProject
                ? ResolveFeedLocation(url, projectDirectory!)
                : ResolveFeedLocation(url, globalDirectory);

            var isProjectFeed = declaredByProject
                && !(globalFeeds.TryGetValue(name, out var globalUrl)
                    && LocationsEqual(
                        ResolveFeedLocation(globalUrl, globalDirectory),
                        resolvedUrl));

            if (isProjectFeed)
            {
                if (logger.IsEnabled(LogLevel.Debug))
                {
                    var redactedLocation = UrlRedaction.Redact(resolvedUrl);
                    LogProjectFeedFound(name, redactedLocation);
                }
            }

            var location = url.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? "remote"
                : "local";

            sources.Add((new NuGetSource
            {
                Name = name,
                Url = resolvedUrl,
                Enabled = true,
                IsProjectFeed = isProjectFeed
            }, location));
        }

        return sources;
    }

    /// <summary>
    /// Reads <c>dependencies:feeds</c> from a single configuration file (no merging).
    /// </summary>
    /// <returns>The declared feeds, or <see langword="null"/> when the file exists but cannot be read.</returns>
    private Dictionary<string, string>? ReadFeeds(string filePath)
    {
        var feeds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(filePath))
        {
            return feeds;
        }

        try
        {
            var directory = Path.GetDirectoryName(filePath)!;
            using var configuration = (ConfigurationRoot)new ConfigurationBuilder()
                .SetBasePath(directory)
                .AddJsonFile(Path.GetFileName(filePath), optional: true, reloadOnChange: false)
                .Build();

            foreach (var feed in configuration.GetSection(FeedsSection).GetChildren())
            {
                if (feed.Value is not null)
                {
                    feeds[feed.Key] = feed.Value;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or FormatException)
        {
            LogFeedFileUnreadable(filePath, ex.Message);
            return null;
        }

        return feeds;
    }

    /// <summary>
    /// Determines the highest-priority provider that supplied an effective feed value.
    /// </summary>
    /// <remarks>
    /// Merged options intentionally forget where a value came from. Consult the real
    /// <see cref="IConfigurationRoot"/> providers instead, so a trusted environment override
    /// is not misclassified because an untrusted project file also contains the same key.
    /// Unknown providers fail closed when the effective value is present in project.json.
    /// </remarks>
    private FeedOrigin GetFeedOrigin(
        string name,
        string effectiveValue,
        IReadOnlyDictionary<string, string> globalFeeds,
        IReadOnlyDictionary<string, string>? projectFeeds)
    {
        if (configuration is IConfigurationRoot root)
        {
            var key = ConfigurationPath.Combine(FeedsSection, name);
            foreach (var provider in root.Providers.Reverse())
            {
                if (!provider.TryGet(key, out var providerValue) || providerValue is null)
                {
                    continue;
                }

                if (provider is EnvironmentVariablesConfigurationProvider)
                {
                    return FeedOrigin.Environment;
                }

                if (provider is FileConfigurationProvider fileProvider)
                {
                    var providerPath = GetProviderPath(fileProvider);
                    if (PathsEqual(providerPath, globalConfigManager.ConfigFilePath))
                    {
                        return FeedOrigin.Global;
                    }

                    if (PathsEqual(providerPath, ProjectConfigPath))
                    {
                        return FeedOrigin.Project;
                    }
                }

                break;
            }
        }

        if (projectFeeds?.TryGetValue(name, out var projectValue) is true
            && string.Equals(projectValue, effectiveValue, StringComparison.Ordinal))
        {
            return FeedOrigin.Project;
        }

        if (globalFeeds.TryGetValue(name, out var globalValue)
            && string.Equals(globalValue, effectiveValue, StringComparison.Ordinal))
        {
            return FeedOrigin.Global;
        }

        return projectFeeds is null && !globalFeeds.ContainsKey(name)
            ? FeedOrigin.Project
            : FeedOrigin.Environment;
    }

    private static string? GetProviderPath(FileConfigurationProvider provider)
    {
        var sourcePath = provider.Source.Path;
        if (string.IsNullOrWhiteSpace(sourcePath))
        {
            return null;
        }

        var physicalPath = provider.Source.FileProvider?.GetFileInfo(sourcePath).PhysicalPath;
        return Path.GetFullPath(physicalPath ?? sourcePath);
    }

    private static bool PathsEqual(string? first, string? second)
    {
        if (first is null || second is null)
        {
            return false;
        }

        return string.Equals(
            Path.GetFullPath(first),
            Path.GetFullPath(second),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>
    /// Resolves a feed location, keeping HTTP URLs and absolute paths unchanged.
    /// </summary>
    /// <param name="url">The URL or path to resolve.</param>
    /// <param name="baseDirectory">Directory of the file that declares the feed.</param>
    /// <returns>The resolved absolute path, or the original URL if it's HTTP or already absolute.</returns>
    internal static string ResolveFeedLocation(string url, string baseDirectory)
    {
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return url;
        }

        if (Path.IsPathRooted(url) || string.IsNullOrEmpty(baseDirectory))
        {
            return url;
        }

        return Path.GetFullPath(Path.Combine(baseDirectory, url));
    }

    /// <summary>
    /// Compares two configured feed locations for trust-equivalent identity.
    /// </summary>
    /// <remarks>
    /// URI scheme and host are case-insensitive. Authority details, escaped path, query and
    /// fragment are ordinal because changing any of them can change the authenticated resource.
    /// </remarks>
    internal static bool LocationsEqual(string first, string second)
    {
        if (Uri.TryCreate(first, UriKind.Absolute, out var firstUri)
            && Uri.TryCreate(second, UriKind.Absolute, out var secondUri)
            && !firstUri.IsFile
            && !secondUri.IsFile)
        {
            return firstUri.Scheme.Equals(secondUri.Scheme, StringComparison.OrdinalIgnoreCase)
                && firstUri.IdnHost.Equals(secondUri.IdnHost, StringComparison.OrdinalIgnoreCase)
                && firstUri.Port == secondUri.Port
                && firstUri.UserInfo.Equals(secondUri.UserInfo, StringComparison.Ordinal)
                && firstUri.GetComponents(UriComponents.Path, UriFormat.UriEscaped)
                    .Equals(secondUri.GetComponents(UriComponents.Path, UriFormat.UriEscaped), StringComparison.Ordinal)
                && firstUri.GetComponents(UriComponents.Query, UriFormat.UriEscaped)
                    .Equals(secondUri.GetComponents(UriComponents.Query, UriFormat.UriEscaped), StringComparison.Ordinal)
                && firstUri.GetComponents(UriComponents.Fragment, UriFormat.UriEscaped)
                    .Equals(secondUri.GetComponents(UriComponents.Fragment, UriFormat.UriEscaped), StringComparison.Ordinal);
        }

        return PathsEqual(first, second);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Feed '{Name}' ({Location}) is declared only in project.json and requires consent")]
    private partial void LogProjectFeedFound(string name, string location);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read feeds from '{FilePath}' ({Error})")]
    private partial void LogFeedFileUnreadable(string filePath, string error);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Using bundled packages from '{BundledDirectory}'")]
    private partial void LogUsingBundledPackages(string bundledDirectory);

    private enum FeedOrigin
    {
        Global,
        Project,
        Environment
    }
}
