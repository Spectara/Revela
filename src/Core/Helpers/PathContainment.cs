using System.Diagnostics.CodeAnalysis;

namespace Spectara.Revela.Core.Helpers;

/// <summary>
/// Path containment checks.
/// </summary>
/// <remarks>
/// Both paths are normalized with <see cref="Path.GetFullPath(string)"/> and trailing separators
/// removed, then compared with <see cref="Path.GetRelativePath(string, string)"/>, which follows the
/// platform's path case sensitivity (case-insensitive on Windows and macOS). Use
/// <see cref="TryValidateContainedPath"/> for
/// filesystem operations: it additionally rejects reparse points below the containing directory.
/// </remarks>
public static class PathContainment
{
    /// <summary>
    /// Returns whether <paramref name="path"/> lies strictly inside <paramref name="containerPath"/>.
    /// </summary>
    /// <param name="containerPath">The containing directory.</param>
    /// <param name="path">The path to check.</param>
    /// <returns><see langword="false"/> when the paths are equal or <paramref name="path"/> is outside.</returns>
    public static bool IsStrictlyInside(string containerPath, string path)
    {
        var relative = GetRelativePath(containerPath, path);
        return relative != "." && !IsOutside(relative);
    }

    /// <summary>
    /// Returns whether <paramref name="path"/> is <paramref name="containerPath"/> itself or lies inside it.
    /// </summary>
    /// <param name="containerPath">The containing directory.</param>
    /// <param name="path">The path to check.</param>
    public static bool IsSameOrInside(string containerPath, string path) =>
        !IsOutside(GetRelativePath(containerPath, path));

    /// <summary>
    /// Returns the full path of <paramref name="path"/> without a trailing directory separator.
    /// </summary>
    /// <param name="path">The path to normalize.</param>
    public static string Normalize(string path) =>
        Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>
    /// Validates a path before a filesystem operation.
    /// </summary>
    /// <remarks>
    /// The containing directory is the trust boundary; neither it nor its ancestors are checked
    /// for links. Descendant links, including those in prefixes of missing paths, are rejected.
    /// This prevents redirection through a symbolic link, junction or other reparse point.
    /// Call this again immediately before a sensitive commit/open.
    /// </remarks>
    /// <param name="containerPath">The containing directory.</param>
    /// <param name="path">The path to validate.</param>
    /// <param name="allowContainer">Whether <paramref name="containerPath"/> itself is allowed.</param>
    /// <param name="normalizedPath">The normalized candidate path when validation succeeds.</param>
    /// <param name="error">Why validation failed; <see langword="null"/> on success.</param>
    public static bool TryValidateContainedPath(
        string containerPath,
        string path,
        bool allowContainer,
        [NotNullWhen(true)] out string? normalizedPath,
        [NotNullWhen(false)] out string? error)
    {
        normalizedPath = null;
        var container = Normalize(containerPath);
        var candidate = Normalize(path);
        if (!(allowContainer ? IsSameOrInside(container, candidate) : IsStrictlyInside(container, candidate)))
        {
            error = $"Path '{path}' is outside '{containerPath}'.";
            return false;
        }

        var current = container;
        if (!string.Equals(candidate, container, GetPathComparison()))
        {
            foreach (var segment in Path.GetRelativePath(container, candidate).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
            {
                current = Path.Combine(current, segment);
                try
                {
                    if (!IsReparsePoint(current))
                    {
                        continue;
                    }
                }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
                {
                    error = $"Path '{path}' crosses an inaccessible path component '{current}': {exception.GetType().Name}.";
                    return false;
                }

                error = $"Path '{path}' crosses the linked path component '{current}'.";
                return false;
            }
        }

        normalizedPath = candidate;
        error = null;
        return true;
    }

    /// <summary>
    /// Ensures <paramref name="directoryPath"/> exists at or below <paramref name="rootDirectory"/>.
    /// </summary>
    /// <remarks>
    /// The selected root and its descendants must not be reparse points. Ancestors of the root
    /// are part of the configured path and are not checked for links.
    /// </remarks>
    public static void EnsureDirectoryExistsWithinRoot(string rootDirectory, string directoryPath)
    {
        var root = Normalize(rootDirectory);
        var directory = ValidateDirectoryWithinRoot(root, directoryPath);
        if (Directory.Exists(directory))
        {
            return;
        }

        var parent = Path.GetDirectoryName(directory);
        if (parent is not null && !string.Equals(directory, root, GetPathComparison()))
        {
            EnsureDirectoryExistsWithinRoot(root, parent);
        }

        Directory.CreateDirectory(directory);
        _ = ValidateDirectoryWithinRoot(root, directory);
    }

    /// <summary>Gets the platform comparison appropriate for filesystem paths.</summary>
    public static StringComparison GetPathComparison() =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

    private static string ValidateDirectoryWithinRoot(string root, string path)
    {
        // Unlike the generic containment check, directory creation forbids even a dangling root link.
        if (IsReparsePoint(root))
        {
            throw new InvalidOperationException($"Directory '{root}' is a reparse point.");
        }

        if (!TryValidateContainedPath(root, path, allowContainer: true, out var directory, out var error))
        {
            throw new InvalidOperationException($"Unsafe path '{path}' under '{root}': {error}");
        }

        return directory;
    }

    private static string GetRelativePath(string containerPath, string path) =>
        Path.GetRelativePath(Normalize(containerPath), Normalize(path));

    private static bool IsOutside(string relative) =>
        Path.IsPathRooted(relative) ||
        relative == ".." ||
        relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    private static bool IsReparsePoint(string path)
    {
        var file = new FileInfo(path);
        if (file.LinkTarget is not null)
        {
            return true;
        }

        var directory = new DirectoryInfo(path);
        if (directory.LinkTarget is not null)
        {
            return true;
        }

        try
        {
            return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return false;
        }
    }
}
