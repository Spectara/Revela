using System.CommandLine;
using Spectara.Revela.Core.Helpers;
using Spectara.Revela.Core.Services;
using Spectara.Revela.Sdk;
using Spectre.Console;

namespace Spectara.Revela.Features.Packages.Commands.Config.Feed;

/// <summary>
/// Command to list all NuGet feeds.
/// </summary>
internal sealed partial class ListCommand(
    ILogger<ListCommand> logger,
    INuGetSourceManager nugetSourceManager)
{
    /// <summary>
    /// Creates the CLI command.
    /// </summary>
    public Command Create()
    {
        var command = new Command("list", "List all NuGet feeds");

        command.SetAction(async (_, cancellationToken) =>
            await ExecuteAsync(cancellationToken));

        return command;
    }

    private async Task<int> ExecuteAsync(CancellationToken cancellationToken)
    {
        try
        {
            LogListingFeeds(logger);

            var sources = await nugetSourceManager.GetAllSourcesWithLocationAsync(cancellationToken);

            var table = new Table()
                .Border(TableBorder.Rounded)
                .AddColumn("Name")
                .AddColumn("URL")
                .AddColumn("Type");

            foreach (var (source, location) in sources)
            {
                var typeStyle = location switch
                {
                    "bundled" => "[magenta]bundled[/]",
                    "built-in" => "[blue]built-in[/]",
                    "local" => "[green]local[/]",
                    _ => "[dim]remote[/]"
                };

                table.AddRow(
                    $"[cyan]{Markup.Escape(source.Name)}[/]",
                    $"[dim]{Markup.Escape(UrlRedaction.Redact(source.Url))}[/]",
                    typeStyle);
            }

            // Feeds declared only in project.json are listed but need consent before restore/install use them.
            var projectFeeds = nugetSourceManager.GetProjectFeeds();
            foreach (var feed in projectFeeds)
            {
                table.AddRow(
                    $"[cyan]{Markup.Escape(feed.Name)}[/]",
                    $"[dim]{Markup.Escape(UrlRedaction.Redact(feed.Url))}[/]",
                    "[yellow]project.json[/]");
            }

            AnsiConsole.Write(table);
            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine($"Total: [cyan]{sources.Count + projectFeeds.Count}[/] feed(s)");

            if (projectFeeds.Count > 0)
            {
                AnsiConsole.MarkupLine($"[yellow]project.json[/] feeds are only used after confirmation or with [cyan]{ProjectFeedConsent.AllowOptionName}[/].");
            }

            // Show bundled packages info if exists
            var bundledDir = ConfigPathResolver.BundledPackagesDirectory;
            if (Directory.Exists(bundledDir))
            {
                var nupkgCount = Directory.GetFiles(bundledDir, "*.nupkg").Length;
                if (nupkgCount > 0)
                {
                    AnsiConsole.MarkupLine($"Bundled: [cyan]{nupkgCount}[/] package(s) in [dim]{Markup.Escape(bundledDir)}[/]");
                }
            }

            AnsiConsole.WriteLine();
            AnsiConsole.MarkupLine($"Config: [dim]{Markup.Escape(ConfigPathResolver.ConfigFilePath)}[/]");

            return 0;
        }
        catch (Exception ex)
        {
            LogListFailed(logger, ex.GetType().Name);
            ErrorPanels.ShowError(
                "Failed to list feeds.",
                Markup.Escape(UrlRedaction.RedactText(ex.Message)));
            return 1;
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Listing NuGet feeds")]
    private static partial void LogListingFeeds(ILogger logger);

    [LoggerMessage(Level = LogLevel.Error, Message = "Failed to list feeds ({ErrorType})")]
    private static partial void LogListFailed(ILogger logger, string errorType);
}
