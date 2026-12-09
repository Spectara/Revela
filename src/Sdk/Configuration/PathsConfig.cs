using Spectara.Revela.Sdk.Abstractions;

namespace Spectara.Revela.Sdk.Configuration;

/// <summary>
/// Configuration for source and output directory paths.
/// </summary>
/// <remarks>
/// <para>
/// Loaded from the "paths" section of project.json.
/// Allows configuring custom locations for source images and generated output.
/// </para>
/// <para>
/// Paths can be:
/// <list type="bullet">
/// <item>Relative to project root (e.g., "source", "dist", "../output")</item>
/// <item>Absolute paths (e.g., "D:\OneDrive\Photos", "/var/www/html")</item>
/// </list>
/// </para>
/// <para>
/// If missing or blank, paths default to the standard Revela project structure.
/// </para>
/// <example>
/// <code>
/// // project.json - Default (can be omitted entirely)
/// {
///   "paths": {
///     "source": "source",
///     "output": "output"
///   }
/// }
///
/// // OneDrive source with local output
/// {
///   "paths": {
///     "source": "D:\\OneDrive\\Photos\\Portfolio",
///     "output": "output"
///   }
/// }
///
/// // Direct server deployment
/// {
///   "paths": {
///     "source": "source",
///     "output": "/var/www/html/photos"
///   }
/// }
/// </code>
/// </example>
/// </remarks>
[RevelaConfig("paths")]
public sealed class PathsConfig
{
    /// <summary>
    /// Configuration section name. Matches the <c>[RevelaConfig]</c> attribute
    /// argument; passed to <c>BindConfiguration</c> at registration time.
    /// </summary>
    public const string Section = "paths";
    /// <summary>
    /// Source directory containing images to process.
    /// </summary>
    /// <remarks>
    /// Can be relative to project root or an absolute path. Missing or blank uses "source".
    /// Use absolute paths for cloud-synced folders (OneDrive, Dropbox, iCloud).
    /// </remarks>
    public string Source
    {
        get;
        set => field = string.IsNullOrWhiteSpace(value) ? "source" : value;
    } = "source";

    /// <summary>
    /// Output directory for generated site files.
    /// </summary>
    /// <remarks>
    /// Can be relative to project root or an absolute path. Missing or blank uses "output".
    /// Use absolute paths for direct webserver deployment.
    /// </remarks>
    public string Output
    {
        get;
        set => field = string.IsNullOrWhiteSpace(value) ? "output" : value;
    } = "output";
}
