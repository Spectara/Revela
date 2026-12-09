using Spectara.Revela.Core.Helpers;
using Spectara.Revela.Tests.Shared.Fixtures;

namespace Spectara.Revela.Tests.Core.Helpers;

[TestClass]
[TestCategory("Unit")]
public sealed class PathContainmentTests
{
    private static readonly bool PathsIgnoreCase = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();
    private static readonly string Root = Path.Combine(Path.GetTempPath(), "revela-containment", "plugins");

    [TestMethod]
    [DataRow("Spectara.Revela.Plugins.Serve")]
    [DataRow("a/b/c")]
    [DataRow("..data")]
    [DataRow("a/../b")]
    [DataRow("Spectara.Revela.Plugins.Serve/")]
    public void IsStrictlyInside_PathBelowContainer_ReturnsTrue(string relative)
    {
        var result = PathContainment.IsStrictlyInside(Root, Path.Combine(Root, relative));

        Assert.IsTrue(result);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("/")]
    [DataRow(".")]
    [DataRow("a/..")]
    [DataRow("..")]
    [DataRow("../plugins-evil")]
    [DataRow("../plugins-evil/x")]
    [DataRow("../../outside")]
    public void IsStrictlyInside_SameOrOutsideContainer_ReturnsFalse(string relative)
    {
        var result = PathContainment.IsStrictlyInside(Root, Path.Combine(Root, relative));

        Assert.IsFalse(result);
    }

    [TestMethod]
    public void IsStrictlyInside_ContainerWithTrailingSeparator_ComparesNormalizedPaths()
    {
        var container = Root + Path.DirectorySeparatorChar;

        Assert.IsTrue(PathContainment.IsStrictlyInside(container, Path.Combine(Root, "child")));
        Assert.IsFalse(PathContainment.IsStrictlyInside(container, Root));
    }

    [TestMethod]
    public void IsStrictlyInside_SiblingWithSharedPrefix_ReturnsFalse()
    {
        var result = PathContainment.IsStrictlyInside(Root, Root + "-evil");

        Assert.IsFalse(result);
    }

    [TestMethod]
    public void IsStrictlyInside_DifferentCase_FollowsPlatformCaseSensitivity()
    {
        var differentCase = Path.Combine(Path.GetDirectoryName(Root)!, "PLUGINS", "child");

        var result = PathContainment.IsStrictlyInside(Root, differentCase);

        Assert.AreEqual(PathsIgnoreCase, result);
    }

    [TestMethod]
    [DataRow("", true)]
    [DataRow("child", true)]
    [DataRow("..", false)]
    [DataRow("../plugins-evil", false)]
    public void IsSameOrInside_ComparedToContainer_IncludesContainerItself(string relative, bool expected)
    {
        var result = PathContainment.IsSameOrInside(Root, Path.Combine(Root, relative));

        Assert.AreEqual(expected, result);
    }

    [TestMethod]
    public void TryValidateContainedPath_MissingDescendant_ValidatesLexically()
    {
        var root = Directory.CreateTempSubdirectory("revela-containment-").FullName;
        try
        {
            var candidate = Path.Combine(root, "missing", "file.txt");

            var result = PathContainment.TryValidateContainedPath(root, candidate, allowContainer: false, out var normalized, out var error);

            Assert.IsTrue(result);
            Assert.AreEqual(Path.GetFullPath(candidate), normalized);
            Assert.IsNull(error);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [TestMethod]
    public void TryValidateContainedPath_LinkedDescendant_RejectsPath()
    {
        var root = Directory.CreateTempSubdirectory("revela-containment-").FullName;
        var outside = Directory.CreateTempSubdirectory("revela-outside-").FullName;
        var link = Path.Combine(root, "linked");
        try
        {
            try
            {
                DirectoryLinkTestHelper.Create(link, outside);
            }
            catch (Exception exception) when (exception is IOException or PlatformNotSupportedException or UnauthorizedAccessException or InvalidOperationException)
            {
                Assert.Inconclusive($"Cannot create a directory link in this test environment: {exception.Message}");
                return;
            }

            var result = PathContainment.TryValidateContainedPath(
                root,
                Path.Combine(link, "file.txt"),
                allowContainer: false,
                out var normalized,
                out var error);

            Assert.IsFalse(result);
            Assert.IsNull(normalized);
            Assert.IsNotNull(error);
        }
        finally
        {
            DirectoryLinkTestHelper.Delete(link);
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }

    [TestMethod]
    public void TryValidateContainedPath_LinkedContainer_ValidatesDescendant()
    {
        using var project = TestProject.Create();
        var link = Path.Combine(project.RootPath, "linked");
        try
        {
            try
            {
                DirectoryLinkTestHelper.Create(link, project.SourcePath);
            }
            catch (Exception exception) when (exception is IOException or PlatformNotSupportedException or UnauthorizedAccessException or InvalidOperationException)
            {
                Assert.Inconclusive($"Cannot create a directory link in this test environment: {exception.Message}");
                return;
            }

            var candidate = Path.Combine(link, "file.txt");
            var result = PathContainment.TryValidateContainedPath(link, candidate, allowContainer: false, out var normalized, out var error);

            Assert.IsTrue(result);
            Assert.AreEqual(candidate, normalized);
            Assert.IsNull(error);
        }
        finally
        {
            DirectoryLinkTestHelper.Delete(link);
        }
    }

    [TestMethod]
    public void EnsureDirectoryExistsWithinRoot_SiblingPath_ThrowsBeforeCreatingDirectory()
    {
        using var project = TestProject.Create();
        var sibling = project.OutputPath + "-sibling";

        Assert.ThrowsExactly<InvalidOperationException>(
            () => PathContainment.EnsureDirectoryExistsWithinRoot(project.OutputPath, sibling));

        Assert.IsFalse(Directory.Exists(sibling));
    }
}
