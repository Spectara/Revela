using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Spectara.Revela.Sdk.Configuration;

namespace Spectara.Revela.Tests.Core.Configuration;

[TestClass]
[TestCategory("Unit")]
public sealed class ThemeConfigTests
{
    [TestMethod]
    [DataRow(null, ThemeConfig.DefaultName)]
    [DataRow("", ThemeConfig.DefaultName)]
    [DataRow(" \t ", ThemeConfig.DefaultName)]
    [DataRow("Noir", "Noir")]
    public void Name_Bound_IsConfiguredNameOrDefault(string? configured, string expected)
    {
        var values = new Dictionary<string, string?>();
        if (configured is not null)
        {
            values["theme:name"] = configured;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddRevelaConfigSections();
        using var provider = services.BuildServiceProvider();

        Assert.AreEqual(expected, provider.GetRequiredService<IOptionsMonitor<ThemeConfig>>().CurrentValue.Name);
    }
}
