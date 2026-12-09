using Spectara.Revela.Core.Abstractions;
using Spectara.Revela.Core.Services;

namespace Spectara.Revela.Tests.Commands.Packages;

[TestClass]
[TestCategory("Unit")]
public sealed class PackageInstallResultTests
{
    [TestMethod]
    public void Equality_SameCaseAndPayload_AreEqual()
    {
        var package = new InstalledPackage("Fixture.Plugin", "1.0.0", ["RevelaPlugin"]);
        PackageInstallResult first = new PackageInstalled(package);
        PackageInstallResult second = new PackageInstalled(package);
        PackageInstallResult failed = new PackageInstallFailed();

        Assert.AreEqual(first, second);
        Assert.IsTrue(first == second);
        Assert.AreEqual(first.GetHashCode(), second.GetHashCode());
        Assert.AreNotEqual(first, failed);
    }

    [TestMethod]
    public void Default_IsEmptyCase()
    {
        var result = default(PackageInstallResult);

        Assert.IsNull(result.Value);
        Assert.IsTrue(result == default);
    }

    [TestMethod]
    public void PayloadCases_NullPayload_Throw()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => new PackageInstalled(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => new PackageWrongPackageType(null!));
        Assert.ThrowsExactly<ArgumentNullException>(() => new PackageDeclarationFailed(null!, "error"));
        Assert.ThrowsExactly<ArgumentNullException>(() => new PackageDeclarationFailed(
            new InstalledPackage("Fixture.Plugin", "1.0.0", ["RevelaPlugin"]),
            null!));
    }
}
