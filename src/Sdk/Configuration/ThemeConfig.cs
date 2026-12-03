using Spectara.Revela.Sdk.Abstractions;
using Spectara.Revela.Sdk.Models;

namespace Spectara.Revela.Sdk.Configuration;

/// <summary>
/// Theme configuration settings.
/// </summary>
/// <remarks>
/// <para>
/// Loaded from the "theme" section of project.json.
/// Contains theme selection and theme-specific options.
/// </para>
/// <para>
/// Image sizes are configured in the theme's Configuration/images.json.
/// A project can override that file under themes/{name}/Configuration/images.json.
/// </para>
/// <example>
/// <code>
/// // project.json
/// {
///   "theme": {
///     "name": "Lumina"
///   }
/// }
/// </code>
/// </example>
/// </remarks>
[RevelaConfig("theme")]
public sealed class ThemeConfig
{
    /// <summary>
    /// Configuration section name. Matches the <c>[RevelaConfig]</c> attribute
    /// argument; passed to <c>BindConfiguration</c> at registration time.
    /// </summary>
    public const string Section = "theme";

    /// <summary>
    /// Theme used when a project doesn't name one.
    /// </summary>
    public const string DefaultName = "Lumina";

    /// <summary>
    /// Name of the theme to use (e.g., "Lumina"). Never empty: a missing, empty or
    /// whitespace-only value becomes <see cref="DefaultName"/>, so a hand-written
    /// project.json without a theme section still works.
    /// </summary>
    public string Name
    {
        get;
        set => field = string.IsNullOrWhiteSpace(value) ? DefaultName : value;
    } = DefaultName;

    /// <summary>
    /// Project-wide photo viewer override. When unset, the theme default is used.
    /// </summary>
    public PhotoViewerMode? PhotoViewer { get; set; }

}
