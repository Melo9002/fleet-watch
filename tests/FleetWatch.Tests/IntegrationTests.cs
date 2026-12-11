using System.Net;
using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace FleetWatch.Tests;

public sealed class IntegrationTests
{
    [Fact]
    public void SqliteSeedPersistsAcrossConnectionsWithoutDuplicates()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.FilePath("test.db");
        var device = new InventoryDevice("synthetic-001", "printers", "printer", "Example 'One'", "192.0.2.5", "A");
        new SqliteInventory(path).Initialize([device]);
        var second = new SqliteInventory(path);
        second.Initialize([device]);
        Assert.Equal(device, Assert.Single(second.ReadAll()));
    }

    [Theory]
    [InlineData("en", "en", "Printers", "Stale", "Access denied")]
    [InlineData("pt-BR", "pt-BR", "Impressoras", "Desatualizado", "Acesso negado")]
    [InlineData("zz-ZZ", "en", "Printers", "Stale", "Access denied")]
    public async Task RealPageRendersBothModulesWithLocalizationAndFallback(string requested, string expected,
        string printers, string stale, string denied)
    {
        using var directory = new TemporaryDirectory();
        using var factory = Configure(directory.Path, true);
        using var client = factory.CreateClient();

        var html = WebUtility.HtmlDecode(await client.GetStringAsync($"/?culture={requested}&ui-culture={requested}"));

        Assert.Contains($"lang=\"{expected}\"", html);
        Assert.Contains($"id=\"printers\">{printers}", html);
        Assert.Contains("id=\"totems\">", html);
        Assert.Contains("CLOCK-DEMO-A", html);
        Assert.Contains(stale, html);
        Assert.Contains(denied, html);
        Assert.True(File.Exists(directory.FilePath("demo.db")));
    }

    [Fact]
    public async Task DemoOffCreatesSeparateEmptyInventoryAndUsesDefaultBranding()
    {
        using var directory = new TemporaryDirectory();
        using var factory = Configure(directory.Path, false);
        using var client = factory.CreateClient();
        var html = await client.GetStringAsync("/?culture=en");
        using var response = await client.GetAsync("/branding/logo");

        Assert.Contains("No devices in this module.", html);
        Assert.Contains("<strong>FleetWatch</strong>", html);
        Assert.DoesNotContain("192.0.2.", html);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(File.Exists(directory.FilePath("inventory.db")));
        Assert.False(File.Exists(directory.FilePath("demo.db")));
    }

    private static WebApplicationFactory<Program> Configure(string path, bool demoMode) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseEnvironment("Testing").ConfigureAppConfiguration((_, config) =>
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["FleetWatch:DataDirectory"] = path,
                    ["FleetWatch:DemoMode"] = demoMode.ToString()
                })));
}
