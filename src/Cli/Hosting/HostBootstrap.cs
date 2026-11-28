using System.CommandLine;
using System.CommandLine.Invocation;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Spectara.Revela.Commands;
using Spectara.Revela.Core.Abstractions;
using Spectara.Revela.Core.Configuration;
using Spectara.Revela.Sdk;
using Spectara.Revela.Sdk.Configuration;
using Spectara.Revela.Sdk.Hosting;
using Spectre.Console;

namespace Spectara.Revela.Cli.Hosting;

/// <summary>
/// Shared host configuration for all CLI entry points.
/// </summary>
/// <remarks>
/// <para>
/// Extracts the common setup logic used by both <c>Cli/Program.cs</c> (dynamic plugin loading)
/// and <c>Cli.Embedded/Program.cs</c> (static plugin references).
/// </para>
/// <para>
/// The only difference between entry points is the <see cref="IPackageSource"/> implementation:
/// <list type="bullet">
/// <item><b>DiskPackageSource</b> — discovers plugins from disk at runtime</item>
/// <item><b>EmbeddedPackageSource</b> — returns statically referenced plugins (AOT-compatible)</item>
/// </list>
/// </para>
/// </remarks>
internal static class HostBootstrap
{
    /// <summary>
    /// Builds and runs the Revela host inside a single guarded region so that a
    /// malformed configuration file surfaces as a friendly panel with exit code 2
    /// instead of a raw unhandled exception.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Configuration files are added to a <see cref="ConfigurationManager"/>
    /// during <see cref="ConfigureRevela"/>, which loads them <b>eagerly</b>. A syntax error in
    /// <c>revela.json</c>, <c>project.json</c>, <c>site.json</c> or <c>logging.json</c> therefore
    /// throws while the host is still being constructed — <em>before</em> the guarded region inside
    /// <see cref="RunRevelaAsync(IHost, string[])"/>. Wrapping <c>create builder → ConfigureRevela → build → run</c>
    /// in one <c>try</c> lets both entry points handle build-time and run-time config errors uniformly.
    /// </para>
    /// <para>
    /// The catch is deliberately narrow: only an <see cref="InvalidDataException"/> whose base
    /// exception is a <see cref="JsonException"/> (the shape thrown by the JSON configuration
    /// providers) is turned into a panel. Any other construction error still surfaces as before.
    /// </para>
    /// </remarks>
    /// <param name="args">CLI arguments.</param>
    /// <param name="packageSource">Source for loading plugins and themes.</param>
    /// <param name="contentRootPath">
    /// Project directory used as the host content root. Defaults to
    /// <see cref="Directory.GetCurrentDirectory"/> when <see langword="null"/>.
    /// </param>
    /// <param name="configureExtra">
    /// Optional host-specific configuration applied after <see cref="ConfigureRevela"/> and before
    /// <c>Build()</c> (e.g. the dynamic CLI registers NuGet package management here).
    /// </param>
    /// <returns>The process exit code.</returns>
    public static Task<int> RunAsync(
        string[] args,
        IPackageSource packageSource,
        string? contentRootPath = null,
        Action<HostApplicationBuilder>? configureExtra = null) =>
        RunAsync(args, (_, _) => packageSource, contentRootPath, configureExtra);

    /// <summary>
    /// Builds and runs the Revela host with a package source that depends on the host
    /// environment and reports discovery problems through the bootstrap logger.
    /// </summary>
    /// <param name="args">CLI arguments.</param>
    /// <param name="createPackageSource">
    /// Creates the package source once configuration and the environment are known.
    /// The logger factory is only valid while packages are loaded.
    /// </param>
    /// <param name="contentRootPath">
    /// Project directory used as the host content root. Defaults to
    /// <see cref="Directory.GetCurrentDirectory"/> when <see langword="null"/>.
    /// </param>
    /// <param name="configureExtra">Optional host-specific configuration applied before <c>Build()</c>.</param>
    /// <returns>The process exit code.</returns>
    public static async Task<int> RunAsync(
        string[] args,
        Func<IHostEnvironment, ILoggerFactory, IPackageSource> createPackageSource,
        string? contentRootPath = null,
        Action<HostApplicationBuilder>? configureExtra = null)
    {
        try
        {
            var builder = CreateBuilder(args, createPackageSource, contentRootPath);
            configureExtra?.Invoke(builder);

            // Disposing the host disposes singletons and flushes the console logger's queue.
            using var host = builder.Build();
            return await host.RunRevelaAsync(args);
        }
        catch (PluginConfigConflictException ex)
        {
            ErrorPanels.ShowError("Plugin configuration conflict", Markup.Escape(ex.Message));
            return ExitCodes.ConfigurationProblem;
        }
        catch (InvalidDataException ex) when (ex.GetBaseException() is JsonException jsonException)
        {
            var path = ExtractConfigFilePath(ex.Message);
            ErrorPanels.ShowConfigFileError(path, jsonException.LineNumber, jsonException.BytePositionInLine);
            return ExitCodes.ConfigurationProblem;
        }
    }

    /// <summary>
    /// Creates the host builder with the Revela configuration chain and services applied.
    /// </summary>
    /// <param name="args">CLI arguments.</param>
    /// <param name="packageSource">Source for loading plugins and themes.</param>
    /// <param name="contentRootPath">
    /// Project directory used as the host content root. Defaults to
    /// <see cref="Directory.GetCurrentDirectory"/> when <see langword="null"/>.
    /// </param>
    /// <returns>The configured builder, ready to build.</returns>
    internal static HostApplicationBuilder CreateBuilder(
        string[] args,
        IPackageSource packageSource,
        string? contentRootPath = null) =>
        CreateBuilder(args, (_, _) => packageSource, contentRootPath);

    private static HostApplicationBuilder CreateBuilder(
        string[] args,
        Func<IHostEnvironment, ILoggerFactory, IPackageSource> createPackageSource,
        string? contentRootPath)
    {
        // No host defaults: they would add appsettings*.json from the project directory,
        // unprefixed environment variables and the CLI arguments as configuration in front of
        // Revela's own layers (see HostBuilderExtensions.AddRevelaConfiguration). Args are
        // deliberately not passed — they belong to System.CommandLine, not to configuration.
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings
        {
            ContentRootPath = contentRootPath ?? Directory.GetCurrentDirectory(),
            EnvironmentName = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT") ?? Environments.Production,
        });

        // Development (e.g. launchSettings.json) keeps the DI validation the host defaults gave it
        if (builder.Environment.IsDevelopment())
        {
            builder.ConfigureContainer(new DefaultServiceProviderFactory(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true,
            }));
        }

        builder.ConfigureRevela(args, createPackageSource);
        return builder;
    }

    /// <summary>
    /// Extracts the file path from the framework message
    /// <c>"Failed to load configuration from file '{path}'."</c> by reading the substring
    /// between the single quotes, falling back to a generic phrase when it can't be found.
    /// </summary>
    private static string ExtractConfigFilePath(string message)
    {
        var start = message.IndexOf('\'', StringComparison.Ordinal);
        if (start >= 0)
        {
            var end = message.IndexOf('\'', start + 1, StringComparison.Ordinal);
            if (end > start + 1)
            {
                return message[(start + 1)..end];
            }
        }

        return "one of your configuration files";
    }

    /// <summary>
    /// Configures the Revela host with all services, configuration, and commands.
    /// </summary>
    /// <param name="builder">The host application builder.</param>
    /// <param name="args">CLI arguments.</param>
    /// <param name="createPackageSource">Creates the source for loading plugins and themes.</param>
    /// <returns>The builder for chaining.</returns>
    public static HostApplicationBuilder ConfigureRevela(
        this HostApplicationBuilder builder,
        string[] args,
        Func<IHostEnvironment, ILoggerFactory, IPackageSource> createPackageSource)
    {
        // Enable UTF-8 output for proper Unicode/emoji rendering
        Console.OutputEncoding = Encoding.UTF8;

        // Pre-build: Load configuration and register services
        builder.AddRevelaConfiguration();
        builder.AddRevelaLogging();
        builder.Services.AddRevelaConfigSections();
        builder.Services.AddCoreServices();
        builder.Services.AddRevelaCommands();
        builder.Services.AddInteractiveMode();

        // Packages load before the host (and its loggers) exist. A bootstrap logger factory
        // with the same providers and levels reports discovery and ConfigureServices
        // problems; disposing it flushes the console queue before the command starts.
        using (var bootstrapLoggerFactory = LoggerFactory.Create(logging => logging.AddRevelaLogging(builder.Configuration)))
        {
            var packageSource = createPackageSource(builder.Environment, bootstrapLoggerFactory);
            builder.Services.AddPackages(packageSource, args, bootstrapLoggerFactory);
        }

        // Build identity (HostKind, Version, Framework, ...) — single source
        // of truth for `--version` and `revela info`. Idempotent registration
        // so tests can override.
        builder.Services.TryAddSingleton<IBuildInfo, BuildInfo>();

        // Console capabilities — single source of truth for "is this an
        // interactive terminal?". Consumed by the interactive-menu launch and
        // by any command/plugin that renders live output. Idempotent so tests
        // can substitute a fake.
        builder.Services.TryAddSingleton<IConsoleCapabilities, ConsoleCapabilities>();

        // Register ProjectEnvironment (runtime info about project location)
        builder.Services.AddOptions<ProjectEnvironment>()
            .Configure<IHostEnvironment>((env, host) => env.Path = host.ContentRootPath);

        return builder;
    }

    /// <summary>
    /// Runs the Revela CLI from a built host.
    /// </summary>
    /// <param name="host">The built host with all services registered.</param>
    /// <param name="args">CLI arguments to parse and execute.</param>
    /// <returns>The exit code.</returns>
    public static Task<int> RunRevelaAsync(this IHost host, string[] args) =>
        host.RunRevelaAsync(args, CommandCancellation.Listen);

    /// <summary>
    /// Runs the Revela CLI from a built host with a custom Ctrl+C owner (tests).
    /// </summary>
    /// <param name="host">The built host with all services registered.</param>
    /// <param name="args">CLI arguments to parse and execute.</param>
    /// <param name="listenForCancellation">Creates the Ctrl+C owner for a direct command run.</param>
    /// <returns>The exit code.</returns>
    internal static async Task<int> RunRevelaAsync(
        this IHost host,
        string[] args,
        Func<CancellationToken, CommandCancellation> listenForCancellation)
    {
        // Guard command construction and both invocation paths: configuration is
        // validated lazily on first IOptions/IOptionsMonitor access, which happens while
        // services are resolved for the command tree or inside a command, so an invalid
        // value (e.g. a stray project.language — see #75, or an out-of-range
        // generate.images.avifEffort) surfaces as an OptionsValidationException here.
        // Render it as a clean, styled panel with no stack trace and exit with code 2
        // instead of crashing.
        try
        {
            var rootCommand = host.UseRevelaCommands();

            // Replace System.CommandLine's default --version action with one that
            // prints the human-readable, host-kind-aware identifier. Same string
            // is used as the first line of `revela info`.
            var buildInfo = host.Services.GetRequiredService<IBuildInfo>();
            var versionOption = rootCommand.Options.OfType<VersionOption>().FirstOrDefault();
            versionOption?.Action = new BuildInfoVersionAction(buildInfo);

            // Warn about plugins:<key> settings no loaded plugin claims (typos, uninstalled plugins).
            host.Services.GetService<UnclaimedPluginConfigReporter>()?.Report();

            // No arguments = the interactive menu. It runs outside System.CommandLine's
            // invocation so Ctrl+C only cancels the command started from the menu, and it
            // decides itself (via IConsoleCapabilities) whether the terminal is interactive.
            if (args.Length == 0)
            {
                var interactiveService = host.Services.GetRequiredService<IInteractiveMenuService>();
                interactiveService.RootCommand = rootCommand;
                return await interactiveService.RunAsync(CancellationToken.None);
            }

            using var cancellation = listenForCancellation(CancellationToken.None);
            return await cancellation.InvokeAsync(rootCommand.Parse(args));
        }
        catch (OptionsValidationException ex)
        {
            ErrorPanels.ShowConfigurationProblem(ex.Failures);
            return ExitCodes.ConfigurationProblem;
        }
        catch (Exception ex)
        {
            // System.CommandLine's default exception handler is off (see CommandCancellation),
            // so mirror it for any other unexpected error, including cancellations that did not
            // come from Ctrl+C (e.g. an HTTP timeout): details to stderr, exit code 1.
            await Console.Error.WriteLineAsync($"Unhandled exception: {ex}");
            return ExitCodes.Error;
        }
    }

    /// <summary>
    /// Synchronous <c>--version</c> action that prints
    /// <see cref="IBuildInfo.FormatVersionLine"/>.
    /// </summary>
    private sealed class BuildInfoVersionAction(IBuildInfo buildInfo) : SynchronousCommandLineAction
    {
        public override bool ClearsParseErrors => true;

        public override int Invoke(ParseResult parseResult)
        {
            parseResult.InvocationConfiguration.Output.WriteLine(buildInfo.FormatVersionLine());
            return ExitCodes.Success;
        }
    }
}
