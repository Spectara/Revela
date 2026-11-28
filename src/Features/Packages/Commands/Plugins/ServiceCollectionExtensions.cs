using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using Polly;
using Spectara.Revela.Core.Abstractions;
using Spectara.Revela.Core.Services;
using Spectara.Revela.Features.Packages.Services;

namespace Spectara.Revela.Features.Packages.Commands.Plugins;

/// <summary>
/// Extension methods for registering Plugins feature services.
/// </summary>
internal static class ServiceCollectionExtensions
{
    /// <summary>
    /// Adds Plugins feature services to the DI container.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddPluginsFeature(this IServiceCollection services)
    {
        // NuGetSourceManager for resolving package sources (supports relative paths)
        services.AddSingleton<INuGetSourceManager, NuGetSourceManager>();

        // Consent prompt for feeds declared only in project.json (restore/install)
        services.AddTransient<ProjectFeedConsent>();

        services.AddTransient<NupkgExtractor>();

        // Install flow shared by plugin/theme install, the wizard and restore
        services.TryAddTransient<PackageDeclarations>();
        services.TryAddTransient<PackageInstallService>();

        // PackageManager with Typed HttpClient
        // Standard resilience handler provides: retry (3x), circuit breaker, timeout
        services.AddHttpClient<PackageManager>(client =>
        {
            client.Timeout = TimeSpan.FromMinutes(10); // ZIP downloads can be large
            client.DefaultRequestHeaders.Add("User-Agent", "Revela-PluginManager/1.0");
        })
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false
        })
        .AddResilienceHandler("package-download-retry", builder =>
        {
            builder.AddRetry(new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = 3,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                Delay = TimeSpan.FromSeconds(2),
                ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
                    .Handle<HttpRequestException>()
                    .Handle<TaskCanceledException>()
                    .HandleResult(response => (int)response.StatusCode >= 500
                        || response.StatusCode is System.Net.HttpStatusCode.RequestTimeout
                            or System.Net.HttpStatusCode.TooManyRequests)
            });
            builder.AddTimeout(TimeSpan.FromMinutes(10));
        });

        // The installer behind PackageInstallService (its presence enables plugin/theme install)
        services.AddTransient<IPackageInstaller>(sp => sp.GetRequiredService<PackageManager>());

        // Commands
        services.AddTransient<PluginListCommand>();
        services.AddTransient<PluginInstallCommand>();
        services.AddTransient<PluginUninstallCommand>();
        services.AddTransient<PluginCommand>();

        return services;
    }
}
