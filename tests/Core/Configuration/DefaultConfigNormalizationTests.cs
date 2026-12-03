using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Spectara.Revela.Sdk.Configuration;

namespace Spectara.Revela.Tests.Core.Configuration;

[TestClass]
[TestCategory("Unit")]
public sealed class DefaultConfigNormalizationTests
{
    [TestMethod]
    [DataRow("paths:source", "", "source")]
    [DataRow("paths:source", " \t ", "source")]
    [DataRow("paths:output", "", "output")]
    [DataRow("paths:output", " \t ", "output")]
    [DataRow("paths:source", "photos", "photos")]
    [DataRow("paths:output", "dist", "dist")]
    public void Paths_BlankValues_UseDefaults(string key, string value, string expected)
    {
        var config = Bind<PathsConfig>(key, value);

        var actual = key.EndsWith("source", StringComparison.Ordinal)
            ? config.Source
            : config.Output;

        Assert.AreEqual(expected, actual);
    }

    [TestMethod]
    [DataRow("", "en")]
    [DataRow(" \t ", "en")]
    [DataRow("de", "de")]
    public void SiteLanguage_BlankValue_UsesDefault(string value, string expected)
    {
        var config = Bind<SiteCoreConfig>("site:language", value);

        Assert.AreEqual(expected, config.Language);
    }

    [TestMethod]
    [DataRow("field", "", "dateTaken")]
    [DataRow("field", " \t ", "dateTaken")]
    [DataRow("field", "filename", "filename")]
    [DataRow("fallback", "", "filename")]
    [DataRow("fallback", " \t ", "filename")]
    [DataRow("fallback", "dateTaken", "dateTaken")]
    public void ImageSorting_BlankValues_UseDefaults(string property, string value, string expected)
    {
        var config = Bind<GenerateConfig>($"generate:sorting:images:{property}", value);
        var imageSort = config.Sorting.Images;
        var actual = property == "field" ? imageSort.Field : imageSort.Fallback;

        Assert.AreEqual(expected, actual);
    }

    private static TConfig Bind<TConfig>(string key, string value)
        where TConfig : class
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [key] = value })
            .Build();
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddRevelaConfigSections();
        using var provider = services.BuildServiceProvider();

        return provider.GetRequiredService<IOptionsMonitor<TConfig>>().CurrentValue;
    }
}
