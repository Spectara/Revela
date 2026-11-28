using Spectara.Revela.Core.Models;
using Spectara.Revela.Core.Services;
using Spectara.Revela.Sdk;
using Spectara.Revela.Sdk.Output;

using Spectre.Console;

namespace Spectara.Revela.Core.Helpers;

/// <summary>
/// Shared helper methods for install commands (theme, plugin).
/// </summary>
public static class InstallCommandHelper
{
    /// <summary>
    /// Choice text for selecting all items in a multi-select prompt.
    /// </summary>
    public const string SelectAllChoice = "[yellow]» All «[/]";

    /// <summary>
    /// Truncates text to a maximum length with ellipsis.
    /// </summary>
    /// <param name="text">The text to truncate.</param>
    /// <param name="maxLength">Maximum length including ellipsis.</param>
    /// <returns>Truncated text or original if shorter than maxLength.</returns>
    public static string Truncate(string text, int maxLength) =>
        text.Length <= maxLength ? text : text[..(maxLength - 3)] + "...";

    /// <summary>
    /// Builds the Spectre markup choice text for a package index entry.
    /// </summary>
    /// <remarks>
    /// The package ID is the first space-delimited token so callers can map a selection back to it.
    /// </remarks>
    /// <param name="package">The package index entry.</param>
    /// <returns>Markup-safe choice text.</returns>
    public static string FormatPackageChoice(PackageIndexEntry package)
    {
        ArgumentNullException.ThrowIfNull(package);
        return $"{Markup.Escape(package.Id)} [dim]({Markup.Escape(package.Version)})[/] - {Markup.Escape(Truncate(package.Description, 40))}";
    }

    /// <summary>
    /// Shows the restart required notice after installing packages.
    /// </summary>
    /// <param name="what">What was installed (e.g., "plugins", "themes").</param>
    public static void ShowRestartNotice(string what)
    {
        AnsiConsole.WriteLine();
        var panel = new Panel($"The installed {Markup.Escape(what)} will be available after restarting Revela.")
            .WithHeader("[bold yellow]Restart Required[/]")
            .WithWarningStyle();
        AnsiConsole.Write(panel);
    }

    /// <summary>
    /// Prints the outcome of a plugin or theme install.
    /// </summary>
    /// <param name="result">The install result.</param>
    /// <param name="packageId">The requested package ID.</param>
    /// <param name="kind">Either <c>plugin</c> or <c>theme</c>.</param>
    /// <param name="nextStep">Markup hint printed after a successful install.</param>
    /// <returns>The exit code (0 on success).</returns>
    public static int ReportInstall(PackageInstallResult result, string packageId, string kind, string nextStep)
    {
        var label = char.ToUpperInvariant(kind[0]) + kind[1..];
        var other = kind == "theme" ? "plugin" : "theme";
        (int ExitCode, string[] Lines) report = result switch
        {
            PackageInstalled { Package: var package } =>
                (0, [
                    $"{OutputMarkers.Success} {label} [cyan]{Markup.Escape(package.Id)}[/] [dim]{Markup.Escape(package.Version)}[/] installed successfully.",
                    nextStep
                ]),
            PackageWrongPackageType { Package: var package } =>
                (1, [
                    $"{OutputMarkers.Error} Package [cyan]{Markup.Escape(package.Id)}[/] is not a {kind} (package types: {Markup.Escape(package.PackageTypes.Count == 0 ? "none" : string.Join(", ", package.PackageTypes))}).",
                    $"  Use [cyan]revela {other} install[/] for {other}s."
                ]),
            PackageDeclarationFailed { Package: var package, Error: var error } =>
                (1, [
                    $"{OutputMarkers.Error} {label} [cyan]{Markup.Escape(package.Id)}[/] [dim]{Markup.Escape(package.Version)}[/] was installed, but declaring it in dependencies.packages failed:",
                    $"  {Markup.Escape(UrlRedaction.RedactText(error))}",
                    "  The installed files were kept; fix the configuration file and install again."
                ]),
            PackageInstallerUnavailable =>
                (1, [$"{OutputMarkers.Error} Installing packages is not available in this edition."]),
            PackageInstallFailed or null =>
                (1, [$"{OutputMarkers.Error} Failed to install {kind} [cyan]{Markup.Escape(UrlRedaction.Redact(packageId))}[/]."]),
        };

        foreach (var line in report.Lines)
        {
            AnsiConsole.MarkupLine(line);
        }

        return report.ExitCode;
    }
}
