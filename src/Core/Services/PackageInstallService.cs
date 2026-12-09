using Spectara.Revela.Core.Abstractions;

namespace Spectara.Revela.Core.Services;

/// <summary>
/// Result of <see cref="PackageInstallService.InstallAsync"/>.
/// </summary>
/// <remarks>
/// Package data is present only for the installed, wrong-package-type and declaration-failed cases.
/// A default value has no case (<see cref="Value"/> is <see langword="null"/>).
/// </remarks>
public readonly union PackageInstallResult(
    PackageInstalled,
    PackageInstallFailed,
    PackageWrongPackageType,
    PackageDeclarationFailed,
    PackageInstallerUnavailable) : IEquatable<PackageInstallResult>
{
    /// <inheritdoc />
    public bool Equals(PackageInstallResult other) => Equals(Value, other.Value);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is PackageInstallResult other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => Value?.GetHashCode() ?? 0;

    /// <summary>Tests whether two package install results are value-equal.</summary>
    public static bool operator ==(PackageInstallResult left, PackageInstallResult right) => left.Equals(right);

    /// <summary>Tests whether two package install results are not value-equal.</summary>
    public static bool operator !=(PackageInstallResult left, PackageInstallResult right) => !left.Equals(right);
}

/// <summary>The package was installed and declared.</summary>
public sealed record PackageInstalled
{
    /// <summary>Creates an installed result.</summary>
    public PackageInstalled(InstalledPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        Package = package;
    }

    /// <summary>The installed package.</summary>
    public InstalledPackage Package { get; }
}

/// <summary>The package could not be downloaded or extracted.</summary>
public sealed record PackageInstallFailed;

/// <summary>
/// The package's nuspec does not declare the required package type; nothing was written or declared.
/// </summary>
public sealed record PackageWrongPackageType
{
    /// <summary>Creates a wrong-package-type result.</summary>
    public PackageWrongPackageType(InstalledPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        Package = package;
    }

    /// <summary>The package identity and declared types.</summary>
    public InstalledPackage Package { get; }
}

/// <summary>The package was installed, but declaring it failed; the installed files are kept.</summary>
public sealed record PackageDeclarationFailed
{
    /// <summary>Creates a declaration-failed result.</summary>
    public PackageDeclarationFailed(InstalledPackage package, string error)
    {
        ArgumentNullException.ThrowIfNull(package);
        ArgumentNullException.ThrowIfNull(error);
        Package = package;
        Error = error;
    }

    /// <summary>The installed package whose declaration failed.</summary>
    public InstalledPackage Package { get; }

    /// <summary>Why declaring the package failed.</summary>
    public string Error { get; }
}

/// <summary>No package installer is available (Standalone edition).</summary>
public sealed record PackageInstallerUnavailable;

/// <summary>
/// The single install/uninstall flow behind <c>plugin install</c>, <c>theme install</c>, the setup
/// wizard and restore's theme fallback.
/// </summary>
/// <remarks>
/// <para>
/// The installer validates the package type against the types declared in the package's own nuspec
/// (not the package index) before it writes any file, so a package of the wrong type never changes
/// the plugin directory.
/// </para>
/// <para>
/// Successful installs are declared via <see cref="PackageDeclarations"/> (project.json inside a
/// project, otherwise revela.json).
/// </para>
/// </remarks>
public sealed class PackageInstallService
{
    private readonly IPackageInstaller? installer;
    private readonly PackageDeclarations declarations;
    private readonly string pluginDirectory;

    /// <summary>
    /// Creates the service for the local plugin directory.
    /// </summary>
    public PackageInstallService(IEnumerable<IPackageInstaller> installers, PackageDeclarations declarations)
        : this(installers, declarations, ConfigPathResolver.LocalPluginDirectory)
    {
    }

    /// <summary>
    /// Creates the service for <paramref name="pluginDirectory"/>.
    /// </summary>
    public PackageInstallService(IEnumerable<IPackageInstaller> installers, PackageDeclarations declarations, string pluginDirectory)
    {
        ArgumentNullException.ThrowIfNull(installers);
        installer = installers.FirstOrDefault();
        this.declarations = declarations;
        this.pluginDirectory = pluginDirectory;
    }

    /// <summary>
    /// Gets whether packages can be installed (only when the Packages feature is loaded).
    /// </summary>
    public bool IsAvailable => installer is not null;

    /// <summary>
    /// Returns whether <paramref name="packageId"/> is installed in the plugin directory.
    /// </summary>
    /// <param name="packageId">The package ID.</param>
    public bool IsInstalled(string packageId) =>
        !string.IsNullOrWhiteSpace(packageId)
        && packageId.IndexOfAny(['/', '\\']) < 0
        && !packageId.Contains("..", StringComparison.Ordinal)
        && File.Exists(Path.Combine(pluginDirectory, packageId, $"{packageId}.dll"));

    /// <summary>
    /// Installs <paramref name="packageId"/> when its nuspec declares <paramref name="requiredPackageType"/>
    /// and declares it.
    /// </summary>
    /// <param name="packageId">The full package ID.</param>
    /// <param name="requiredPackageType">The required NuGet package type (see <see cref="PackageIds"/>).</param>
    /// <param name="version">Exact version, or <see langword="null"/>/<c>latest</c> for the newest allowed version.</param>
    /// <param name="source">Optional feed name, URL or folder.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The outcome.</returns>
    public async Task<PackageInstallResult> InstallAsync(
        string packageId,
        string requiredPackageType,
        string? version = null,
        string? source = null,
        CancellationToken cancellationToken = default)
    {
        if (installer is null)
        {
            return new PackageInstallerUnavailable();
        }

        var result = await installer.InstallAsync(packageId, requiredPackageType, version, source, cancellationToken);
        if (result is not PackageInstalled installed)
        {
            return result;
        }

        var package = installed.Package;
        try
        {
            await declarations.DeclareAsync(package.Id, package.Version, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new PackageDeclarationFailed(package, $"{declarations.TargetPath}: {ex.Message}");
        }

        return new PackageInstalled(package);
    }

    /// <summary>
    /// Removes the package files and its declaration.
    /// </summary>
    /// <param name="packageId">The full package ID.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> when the package was installed and removed.</returns>
    public async Task<bool> UninstallAsync(string packageId, CancellationToken cancellationToken = default)
    {
        if (installer is null || !await installer.UninstallAsync(packageId, cancellationToken))
        {
            return false;
        }

        await declarations.RemoveAsync(packageId, cancellationToken);
        return true;
    }
}
