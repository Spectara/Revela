using Spectara.Revela.Features.Generate.Models;

namespace Spectara.Revela.Features.Generate.Infrastructure;

/// <summary>
/// Builds hierarchical navigation from source directory structure
/// </summary>
/// <remarks>
/// <para>
/// Scans directories recursively and creates a navigation tree:
/// </para>
/// <list type="bullet">
///   <item><description>Directories with images → galleries (leaf nodes with URL)</description></item>
///   <item><description>Directories without images → sections (branch/column nodes)</description></item>
///   <item><description>Sort prefixes stripped from display names</description></item>
///   <item><description>Natural sorting (1, 2, 10 not 1, 10, 2)</description></item>
///   <item><description>_index.revela frontmatter for custom titles, slugs, descriptions</description></item>
/// </list>
/// <para>
/// Example directory structure:
/// </para>
/// <code>
/// content/
/// ├── 01 Events/
/// │   ├── _index.revela       → Metadata: title, description, etc.
/// │   ├── 2024 Wedding/
/// │   │   └── *.jpg           → Gallery: "2024 Wedding"
/// │   └── 2023 Party/
/// │       └── *.jpg           → Gallery: "2023 Party"
/// └── 02 Portraits/
///     └── *.jpg               → Gallery: "Portraits"
/// </code>
/// </remarks>
internal sealed partial class NavigationBuilder(ILogger<NavigationBuilder> logger)
{
    /// <summary>
    /// Builds navigation tree from source directory
    /// </summary>
    /// <param name="sourceDirectory">Root content directory</param>
    /// <param name="currentPath">Current page path for active state (e.g., "events/2024/")</param>
    /// <param name="sortDescending">Sort folders in descending order</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>List of top-level navigation items</returns>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Design",
        "CA1054:URI-like parameters should not be strings",
        Justification = "currentPath is a relative path segment, not a full URI")]
    public async Task<IReadOnlyList<NavigationItem>> BuildAsync(
        string sourceDirectory,
        string? currentPath = null,
        bool sortDescending = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceDirectory);

        LogBuildingNavigation(logger, sourceDirectory);

        var items = await BuildNavigationRecursiveAsync(
            new DirectoryInfo(sourceDirectory),
            pathSegments: [],
            currentPath ?? string.Empty,
            sortDescending,
            cancellationToken);

        var itemCount = CountItems(items);
        LogNavigationComplete(logger, itemCount);

        return items;
    }

    /// <summary>
    /// Recursively builds navigation from directory structure
    /// </summary>
    private async Task<List<NavigationItem>> BuildNavigationRecursiveAsync(
        DirectoryInfo directory,
        List<string> pathSegments,
        string currentPath,
        bool sortDescending,
        CancellationToken cancellationToken)
    {
        if (!directory.Exists)
        {
            return [];
        }

        var items = new List<NavigationItem>();

        // Get and sort subdirectories
        var subdirectories = directory
            .EnumerateDirectories()
            .Where(d => !d.Name.StartsWith('.', StringComparison.Ordinal) && !d.Name.StartsWith('_', StringComparison.Ordinal))  // Skip hidden and system dirs
            .SortNatural(sortDescending)
            .ToList();

        foreach (var subdir in subdirectories)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Load metadata from _index.revela if present
            var indexPath = Path.Combine(subdir.FullName, RevelaParser.IndexFileName);
            var hasIndexFile = File.Exists(indexPath);
            var metadata = hasIndexFile
                ? RevelaParser.Parse(await File.ReadAllTextAsync(indexPath, cancellationToken))
                : DirectoryMetadata.Empty;

            // Use metadata title or extract from folder name
            var displayName = metadata.Title ?? GallerySorter.ExtractDisplayName(subdir.Name);

            // Use metadata slug or generate from folder name (strips sort prefix, creates URL-safe slug)
            var pathSegment = metadata.Slug ?? UrlBuilder.ToSlug(subdir.Name);
            var newPathSegments = new List<string>(pathSegments) { pathSegment };
            var url = UrlBuilder.BuildPath([.. newPathSegments]);

            // Check if directory contains images
            var hasImages = HasImages(subdir);

            // A page exists if it has images OR has _index.revela (but not containers)
            var isPage = (hasImages || hasIndexFile) && !metadata.Container;

            // Recursively get children
            var children = await BuildNavigationRecursiveAsync(
                subdir,
                newPathSegments,
                currentPath,
                sortDescending,
                cancellationToken);

            // Determine if this item is active
            var isActive = !string.IsNullOrEmpty(currentPath) &&
                          (currentPath.Equals(url, StringComparison.OrdinalIgnoreCase) ||
                           currentPath.StartsWith(url, StringComparison.OrdinalIgnoreCase));

            // Create navigation item
            // - Has images or _index.md → has URL (it's a page)
            // - No page + has children → section header (no URL)
            // - No page + no children → skip (empty folder)

            if (!isPage && children.Count == 0)
            {
                LogSkippingEmptyDirectory(logger, subdir.FullName);
                continue;
            }

            items.Add(new NavigationItem
            {
                Text = displayName,
                Url = isPage ? url : null,  // Pages have URLs
                Description = metadata.Description,
                Active = isActive,
                Hidden = metadata.Hidden,
                Pinned = metadata.Pinned,
                Children = children
            });
        }

        return items;
    }

    /// <summary>
    /// Checks if a directory contains image files
    /// </summary>
    private static bool HasImages(DirectoryInfo directory)
    {
        return directory
            .EnumerateFiles()
            .Any(f => SupportedImageExtensions.IsSupported(f.Extension));
    }

    /// <summary>
    /// Counts total items in navigation tree (recursive)
    /// </summary>
    private static int CountItems(IReadOnlyList<NavigationItem> items)
    {
        var count = items.Count;
        foreach (var item in items)
        {
            count += CountItems(item.Children);
        }

        return count;
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Building navigation from: {SourceDirectory}")]
    private static partial void LogBuildingNavigation(ILogger logger, string sourceDirectory);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Skipping empty directory: {Directory}")]
    private static partial void LogSkippingEmptyDirectory(ILogger logger, string directory);

    [LoggerMessage(Level = LogLevel.Information, Message = "Navigation complete: {Count} items")]
    private static partial void LogNavigationComplete(ILogger logger, int count);
}

