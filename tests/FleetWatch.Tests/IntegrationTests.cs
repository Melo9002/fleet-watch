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
    public async Task DashboardShowsReplacementWarningsAndKeepsOptionalColumnsOutOfTheDefaultView()
    {
        using var directory = new TemporaryDirectory();
        using var factory = Configure(directory.Path, true);
        using var client = factory.CreateClient();
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/?culture=en&Module=printers"));
        Assert.Contains("/Device?id=demo-printer-replaced#device-events", page);
        Assert.Contains("Suspected premature replacement in the past 7 days", page);
        Assert.Contains("Black toner", page);
        Assert.Contains("Imaging drum", page);
        Assert.DoesNotContain("data-column=\"Cyan\"", page);
        Assert.Contains("Serial number", page);
        Assert.Contains("Room / area", page);
        Assert.Contains("Printer model", page);
        Assert.Contains("Developed by Blue9002", page);
        Assert.Contains("MIT License", await client.GetStringAsync("/license"));

        var partial = WebUtility.HtmlDecode(await client.GetStringAsync("/?handler=Panel&culture=en&Module=printers&Color=true&Details=true"));
        Assert.Contains("id=\"overview-summary\"", partial);
        Assert.Contains("id=\"overview-results\"", partial);
        Assert.Contains("data-column=\"Cyan\"", partial);
        Assert.Contains("/Device?id=demo-printer-replaced#device-events", partial);

        var sorted = WebUtility.HtmlDecode(await client.GetStringAsync("/?Module=printers&Sort=Black&Descending=true"));
        Assert.Contains("data-column=\"Black\" aria-sort=\"descending\"", sorted);

        var log = WebUtility.HtmlDecode(await client.GetStringAsync("/?handler=ReplacementLog&culture=en"));
        Assert.Contains("Possible premature replacement", log);
        Assert.Contains("Previous level", log);
        Assert.Contains("Current level", log);
        Assert.Contains("92%", log);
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
