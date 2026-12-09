using System.Collections.Frozen;
using System.CommandLine;
using System.Globalization;

using Microsoft.Extensions.Options;

using Spectara.Revela.Plugins.Source.Calendar.Configuration;
using Spectara.Revela.Plugins.Source.Calendar.Services;
using Spectara.Revela.Sdk;
using Spectara.Revela.Sdk.Output;
using Spectara.Revela.Sdk.Services;

using Spectre.Console;

namespace Spectara.Revela.Plugins.Source.Calendar.Commands;

/// <summary>
/// Command to fetch iCal feeds and save them to the source directory.
/// </summary>
internal sealed partial class CalendarFetchCommand(
    ILogger<CalendarFetchCommand> logger,
    ICalFetcher fetcher,
    IOptionsMonitor<SourceCalendarConfig> config,
    IPathResolver pathResolver)
{
    private static readonly FrozenSet<string> ReservedOutputSegments = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".revela",
        ProjectPaths.Static,
        ProjectPaths.SharedImages,
        ProjectPaths.Themes,
        ProjectPaths.Plugins,
        "_index.revela",
        ".git",
        ".svn",
        ".hg",
        ".idea",
        ".vscode",
        "bin",
        "obj",
        "node_modules",
    }.ToFrozenSet();

    public Command Create()
    {
        var command = new Command("fetch", "Fetch iCal feeds and save to source directory");
        var nameOption = new Option<string?>("--name", "-n")
        {
            Description = "Fetch only the named feed (default: fetch all)"
        };
        command.Options.Add(nameOption);

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var name = parseResult.GetValue(nameOption);
            return await ExecuteAsync(name, cancellationToken);
        });

        return command;
    }

    private async Task<int> ExecuteAsync(string? feedName, CancellationToken cancellationToken)
    {
        var feeds = config.CurrentValue.Feeds;
        var sourcePath = pathResolver.SourcePath;

        if (feeds.Count == 0)
        {
            ErrorPanels.ShowWarning(
                "No Feeds Configured",
                "[yellow]No iCal feeds configured.[/]\n\n" +
                $"Add feeds to [cyan]project.json[/] under [cyan]{SourceCalendarConfig.Section}[/]:\n\n" +
                "[dim]\"plugins\": {\n" +
                "  \"calendarFeeds\": {\n" +
                "    \"feeds\": {\n" +
                "      \"booking\": {\n" +
                "        \"url\": \"https://ical.example.com/calendar.ics\",\n" +
                "        \"output\": \"availability/bookings.ics\"\n" +
                "      }\n" +
                "    }\n" +
                "  }\n" +
                "}[/]");
            return 1;
        }

        var feedsToFetch = feeds.AsEnumerable();
        if (feedName is not null)
        {
            if (!feeds.ContainsKey(feedName))
            {
                ErrorPanels.ShowWarning(
                    "Feed Not Found",
                    $"[yellow]Feed '{Markup.Escape(feedName)}' not found.[/]\n\n" +
                    $"Available feeds: {Markup.Escape(string.Join(", ", feeds.Keys))}");
                return 1;
            }

            feedsToFetch = feeds.Where(f => f.Key.Equals(feedName, StringComparison.OrdinalIgnoreCase));
        }

        var fetchedCount = 0;
        var totalBytes = 0L;
        var selectedFeeds = feedsToFetch.ToList();
        var pathComparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
        var uniqueDestinations = new HashSet<string>(
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        foreach (var (name, feedConfig) in selectedFeeds)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(feedConfig.Url))
                {
                    throw new ArgumentException("A feed URL is required.");
                }

                var destination = ResolveOutputPath(sourcePath, feedConfig.Output);
                if (uniqueDestinations.Any(existing =>
                        destination.StartsWith(existing + Path.DirectorySeparatorChar, pathComparison) ||
                        existing.StartsWith(destination + Path.DirectorySeparatorChar, pathComparison)) ||
                    !uniqueDestinations.Add(destination))
                {
                    throw new ArgumentException("Selected output files must be distinct and cannot be parents of one another.");
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
                AnsiConsole.MarkupLine($"{OutputMarkers.Error} [cyan]{Markup.Escape(name)}[/] - invalid feed output or configuration. Use a unique relative file below the source directory, without links.");
                LogFetchFailed(name, "Invalid feed output or configuration");
                return 1;
            }
        }

        foreach (var (name, feedConfig) in selectedFeeds)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var outputPath = ResolveOutputPath(sourcePath, feedConfig.Output);
                var bytes = await fetcher.FetchAsync(feedConfig.Url, sourcePath, outputPath, cancellationToken);
                totalBytes += bytes;
                fetchedCount++;
                AnsiConsole.MarkupLine($"{OutputMarkers.Success} [cyan]{Markup.Escape(name)}[/] → {Markup.Escape(feedConfig.Output)}");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                AnsiConsole.MarkupLine($"{OutputMarkers.Error} [cyan]{Markup.Escape(name)}[/] - download timed out; previous file was retained.");
                LogFetchFailed(name, "Download timed out");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                AnsiConsole.MarkupLine($"{OutputMarkers.Error} [cyan]{Markup.Escape(name)}[/] - download failed; check the feed configuration, network and output permissions. Previous file was retained.");
                LogFetchFailed(name, ex.GetType().Name);
            }
        }

        if (fetchedCount > 0)
        {
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine($"[green]Fetched {fetchedCount} feed(s)[/] ({FormatBytes(totalBytes)})");
        }

        return fetchedCount == selectedFeeds.Count ? 0 : 1;
    }

    private static string ResolveOutputPath(string sourcePath, string output)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            throw new ArgumentException("Invalid feed output file.", nameof(output));
        }

        var normalized = output.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);
        if (Path.IsPathRooted(normalized)
            || normalized.Contains(':', StringComparison.Ordinal)
            || normalized.EndsWith('/', StringComparison.Ordinal)
            || normalized.EndsWith('\\', StringComparison.Ordinal))
        {
            throw new ArgumentException("Feed output must be a relative .ics file below the source directory.", nameof(output));
        }

        var root = Path.GetFullPath(sourcePath);
        var destination = Path.GetFullPath(normalized, root);
        var relative = Path.GetRelativePath(root, destination);

        if (relative == "."
            || relative == ".."
            || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            || Path.IsPathRooted(relative))
        {
            throw new ArgumentException("Feed output must be below the source directory.", nameof(output));
        }

        if (!destination.EndsWith(".ics", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Feed output must use the .ics extension.", nameof(output));
        }

        ValidateOutputTree(root, relative, destination);
        return destination;
    }

    private static void ValidateOutputTree(string root, string relativePath, string destination)
    {
        var current = root;
        var segments = relativePath.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        foreach (var segment in segments)
        {
            if (segment is "." or ".." || string.IsNullOrEmpty(segment))
            {
                throw new ArgumentException("Feed output contains an invalid path segment.", nameof(destination));
            }

            if (segment.StartsWith('.', StringComparison.Ordinal) || ReservedOutputSegments.Contains(segment))
            {
                throw new ArgumentException("Feed output path is in a reserved or authored source tree.", nameof(destination));
            }

            current = Path.Combine(current, segment);
            var attributes = GetPathAttributes(current);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                throw new ArgumentException("Feed output path cannot pass through a link or reparse point.", nameof(destination));
            }

            if (File.Exists(current) && !string.Equals(
                    current,
                    destination,
                    OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
                        ? StringComparison.OrdinalIgnoreCase
                        : StringComparison.Ordinal))
            {
                throw new ArgumentException("Feed output path cannot traverse an existing file.", nameof(destination));
            }

            if (Directory.Exists(current))
            {
                var authoredIndex = Path.Combine(current, "_index.revela");
                if (File.Exists(authoredIndex))
                {
                    throw new ArgumentException("Feed output path cannot be placed in an authored page tree.", nameof(destination));
                }
            }
        }

        var destinationAttributes = GetPathAttributes(destination);
        if ((destinationAttributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new ArgumentException("Feed output destination cannot be a link or reparse point.", nameof(destination));
        }

        if (Directory.Exists(destination))
        {
            throw new ArgumentException("Feed output must be a file, not a directory.", nameof(destination));
        }

        var destinationDirectory = Path.GetDirectoryName(destination) ?? root;
        var directoryAttributes = GetPathAttributes(destinationDirectory);
        if ((directoryAttributes & FileAttributes.ReparsePoint) != 0)
        {
            throw new ArgumentException("Feed output directory cannot be a link or reparse point.", nameof(destination));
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

    private static string FormatBytes(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:F1} KB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0):F1} MB")
    };

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to fetch feed '{Name}': {Reason}")]
    private partial void LogFetchFailed(string name, string reason);
}
