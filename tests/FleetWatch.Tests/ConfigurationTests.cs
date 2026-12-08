using FleetWatch.Web.Configuration;
using Microsoft.Extensions.Configuration;

namespace FleetWatch.Tests;

public sealed class ConfigurationTests
{
    [Fact]
    public void MissingOptionalFileUsesSafeDemoDefaults()
    {
        var configuration = new ConfigurationManager();
        FleetWatchSettings.AddDeploymentFile(configuration, null);

        var settings = FleetWatchSettings.Read(configuration);

        Assert.True(settings.DemoMode);
        Assert.Equal(180, settings.StaleAfterSeconds);
        Assert.True(Path.IsPathFullyQualified(settings.DataDirectory));
        Assert.EndsWith("demo.db", settings.DatabasePath, StringComparison.Ordinal);
    }

    [Fact]
    public void LoadsDeploymentFileAndAllowsOverrides()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.FilePath("example.json");
        File.WriteAllText(path, """
            { "FleetWatch": { "DemoMode": false, "StaleAfterSeconds": 360, "Branding": { "OrganizationName": "Example" } } }
            """);
        var configuration = new ConfigurationManager();
        FleetWatchSettings.AddDeploymentFile(configuration, path);
        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["FleetWatch:StaleAfterSeconds"] = "600",
            ["FleetWatch:DataDirectory"] = directory.Path
        });

        var settings = FleetWatchSettings.Read(configuration);

        Assert.False(settings.DemoMode);
        Assert.Equal(600, settings.StaleAfterSeconds);
        Assert.Equal("Example", settings.Branding.OrganizationName);
        Assert.Equal(directory.FilePath("inventory.db"), settings.DatabasePath);
    }

    [Fact]
    public void ExplicitMissingOrMalformedFilesFail()
    {
        using var directory = new TemporaryDirectory();
        Assert.Throws<FileNotFoundException>(() => FleetWatchSettings.AddDeploymentFile(
            new ConfigurationManager(), directory.FilePath("missing.json")));
        var malformed = directory.FilePath("broken.json");
        File.WriteAllText(malformed, "{broken");
        Assert.Throws<InvalidDataException>(() => FleetWatchSettings.AddDeploymentFile(new ConfigurationManager(), malformed));
    }

    [Theory]
    [InlineData("FleetWatch:StaleAfterSeconds", "0")]
    [InlineData("FleetWatch:StaleAfterSeconds", "invalid")]
    [InlineData("FleetWatch:DataDirectory", "relative/path")]
    public void InvalidSettingsFailValidation(string key, string value)
    {
        var configuration = new ConfigurationManager();
        configuration[key] = value;
        Assert.Throws<InvalidOperationException>(() => FleetWatchSettings.Read(configuration));
    }
}
