using System.CommandLine;
using System.Text.Json.Nodes;

using Microsoft.Extensions.Options;

using Spectara.Revela.Core.Abstractions;
using Spectara.Revela.Core.Helpers;
using Spectara.Revela.Sdk;
using Spectara.Revela.Sdk.Configuration;
using Spectara.Revela.Sdk.Configuration.Keys;
using Spectara.Revela.Sdk.Hosting;
using Spectara.Revela.Sdk.Output;
using Spectara.Revela.Sdk.Services;

using Spectre.Console;

namespace Spectara.Revela.Features.Generate.Commands;

/// <summary>
/// Command to configure source and output directory paths.
/// </summary>
/// <remarks>
/// <para>
/// Allows users to configure custom locations for source images
/// and generated output. Useful for:
/// </para>
/// <list type="bullet">
/// <item>OneDrive/Dropbox: Source images in cloud-synced folder</item>
/// <item>Direct deployment: Output directly to webserver directory</item>
/// </list>
/// </remarks>
internal sealed partial class ConfigPathsCommand(
    ILogger<ConfigPathsCommand> logger,
    IOptions<ProjectEnvironment> projectEnvironment,
    IOptionsMonitor<PathsConfig> pathsConfig,
    IPathResolver pathResolver,
    IConfigService configService,
    IConsoleCapabilities consoleCapabilities)
{
    /// <summary>
    /// Creates the command definition.
    /// </summary>
    public Command Create()
    {
        var command = new Command("paths", "Configure source and output directory paths");

        var sourceOption = new Option<string?>("--source", "-s")
        {
            Description = "Source directory for images (relative or absolute path)"
        };
        var outputOption = new Option<string?>("--output", "-o")
        {
            Description = "Output directory for generated site (relative or absolute path)"
        };

        command.Options.Add(sourceOption);
        command.Options.Add(outputOption);

        command.SetAction(async (parseResult, cancellationToken) =>
        {
            var source = parseResult.GetValue(sourceOption);
            var output = parseResult.GetValue(outputOption);

            return await ExecuteAsync(source, output, cancellationToken);
        });

        return command;
    }

    /// <summary>
    /// Executes the paths configuration.
    /// </summary>
    public async Task<int> ExecuteAsync(
        string? sourceArg,
        string? outputArg,
        CancellationToken cancellationToken)
    {
        if (!configService.IsProjectInitialized())
        {
            ErrorPanels.ShowNotAProjectError();
            return 1;
        }

        // Determine if interactive mode (no arguments provided)
        var isInteractive = sourceArg is null && outputArg is null;
        if (isInteractive && !consoleCapabilities.EnsureInteractive(
            InteractiveInput.NoOptionsGiven,
            "revela config paths --source <dir> [--output <dir>]"))
        {
            return 1;
        }

        // Get current config
        var current = pathsConfig.CurrentValue;
        var defaults = new PathsConfig();

        string source, output;

        if (isInteractive)
        {
            AnsiConsole.MarkupLine("[cyan]Configure source and output paths[/]\n");

            // Show current values
            AnsiConsole.MarkupLine($"[dim]Current source:[/] {Markup.Escape(current.Source)}");
            AnsiConsole.MarkupLine($"[dim]  → Resolves to:[/] {Markup.Escape(pathResolver.SourcePath)}");
            AnsiConsole.MarkupLine($"[dim]Current output:[/] {Markup.Escape(current.Output)}");
            AnsiConsole.MarkupLine($"[dim]  → Resolves to:[/] {Markup.Escape(pathResolver.OutputPath)}");
            AnsiConsole.WriteLine();

            // Prompt for source path
            source = AnsiConsole.Prompt(
                new TextPrompt<string>("[cyan]Source directory[/]:")
                    .DefaultValue(current.Source)
                    .AllowEmpty());

            // Prompt for output path
            output = AnsiConsole.Prompt(
                new TextPrompt<string>("[cyan]Output directory[/]:")
                    .DefaultValue(current.Output)
                    .AllowEmpty());

            // Use defaults if empty
            if (string.IsNullOrWhiteSpace(source))
            {
                source = current.Source;
            }

            if (string.IsNullOrWhiteSpace(output))
            {
                output = current.Output;
            }
        }
        else
        {
            // CLI mode: use provided values or keep current
            source = sourceArg ?? current.Source;
            output = outputArg ?? current.Output;
            if (string.IsNullOrWhiteSpace(source))
            {
                source = defaults.Source;
            }

            if (string.IsNullOrWhiteSpace(output))
            {
                output = defaults.Output;
            }
        }

        // Check if anything changed
        var hasChanges = source != current.Source || output != current.Output;

        if (!hasChanges)
        {
            // Create default directories to help new users get started
            EnsureDefaultDirectoriesExist(source, output, defaults);

            AnsiConsole.MarkupLine($"{OutputMarkers.Info} Using default paths");
            AnsiConsole.MarkupLine($"  [dim]Source:[/] {Markup.Escape(source)}");
            AnsiConsole.MarkupLine($"  [dim]Output:[/] {Markup.Escape(output)}");
            return 0;
        }

        // Update config using deep merge
        var updates = new JsonObject
        {
            [PathsConfigKeys.Section] = new JsonObject
            {
                [PathsConfigKeys.Source] = source,
                [PathsConfigKeys.Output] = output
            }
        };

        await configService.UpdateProjectConfigAsync(updates, cancellationToken);

        // Create default directories (only if using defaults, not custom paths)
        EnsureDefaultDirectoriesExist(source, output, defaults);

        LogPathsConfigured(logger, source, output);

        // Show result with resolved paths
        var projectPath = projectEnvironment.Value.Path;
        var resolvedSource = Path.IsPathRooted(source)
            ? Path.GetFullPath(source)
            : Path.GetFullPath(Path.Combine(projectPath, source));
        var resolvedOutput = Path.IsPathRooted(output)
            ? Path.GetFullPath(output)
            : Path.GetFullPath(Path.Combine(projectPath, output));

        AnsiConsole.MarkupLine($"{OutputMarkers.Success} Paths configured");
        AnsiConsole.MarkupLine($"  [dim]Source:[/] {Markup.Escape(source)} → [cyan]{Markup.Escape(resolvedSource)}[/]");
        AnsiConsole.MarkupLine($"  [dim]Output:[/] {Markup.Escape(output)} → [cyan]{Markup.Escape(resolvedOutput)}[/]");

        // Warn if source directory doesn't exist (for custom paths that user provided)
        if (!Directory.Exists(resolvedSource))
        {
            AnsiConsole.MarkupLine($"\n{OutputMarkers.Warning} Source directory does not exist yet: [dim]{Markup.Escape(resolvedSource)}[/]");
        }

        return 0;
    }

    /// <summary>
    /// Creates directories only if they match the default paths.
    /// </summary>
    /// <remarks>
    /// This helps new users get started by showing them where to put images.
    /// Custom paths (like "D:\OneDrive\Photos") are not created - the user
    /// is expected to have set them up already.
    /// </remarks>
    private static void EnsureDefaultDirectoriesExist(string source, string output, PathsConfig defaults)
    {
        if (source == defaults.Source)
        {
            Directory.CreateDirectory(source);
        }

        if (output == defaults.Output)
        {
            Directory.CreateDirectory(output);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Paths configured: source='{Source}', output='{Output}'")]
    private static partial void LogPathsConfigured(ILogger logger, string source, string output);
}

