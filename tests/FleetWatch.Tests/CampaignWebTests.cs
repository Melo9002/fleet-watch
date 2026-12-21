using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using FleetWatch.Web.Configuration;
using FleetWatch.Web.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FleetWatch.Tests;

public sealed partial class CampaignWebTests
{
    [Fact]
    public async Task DashboardSortExportLanguageAndReplacementHistoryUsePersistedReadings()
    {
        using var data = new TemporaryDirectory();
        await using var factory = CreateHost(data.Path);
        using var client = factory.CreateClient();
        var query = "/?Module=printers&Sort=Black";
        var page = await client.GetStringAsync(query + "&culture=pt-BR");
        Assert.Contains("lang=\"pt-BR\"", page);
        Assert.DoesNotContain("TOTEM-DEMO-A", page);
        Assert.True(page.IndexOf("PRN-DEMO-C", StringComparison.Ordinal) < page.IndexOf("PRN-DEMO-A", StringComparison.Ordinal));
        var partial = await client.GetStringAsync(query + "&handler=Panel");
        Assert.DoesNotContain("<!doctype", partial, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Impressoras", partial);
        using var csv = await client.GetAsync(query + "&handler=Export");
        Assert.Equal("text/csv", csv.Content.Headers.ContentType?.MediaType);
        Assert.Contains("PRN-DEMO-C", await csv.Content.ReadAsStringAsync());

        var device = WebUtility.HtmlDecode(await client.GetStringAsync("/Device?id=demo-printer-replaced"));
        Assert.Contains("Possível troca antecipada", device);
        Assert.Contains("92%", device);
        Assert.Contains("32%", device);
        Assert.Contains("lang=\"pt-BR\"", device);
    }

    [Fact]
    public async Task AuthenticationCsrfAndSettingsFormSaveOnlyApprovedValues()
    {
        using var data = new TemporaryDirectory();
        var path = data.FilePath("deployment.json");
        File.WriteAllText(path, """{ "FleetWatch": { "Branding": { "OrganizationName": "Example Lab" } } }""");
        var password = Guid.NewGuid().ToString("N");
        await using var factory = CreateHost(data.Path, path, OperatorAccounts.Hash(password));
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        Assert.Equal(HttpStatusCode.Redirect, (await client.GetAsync("/Settings")).StatusCode);
        var login = await client.GetStringAsync("/Login");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/Login", new FormUrlEncodedContent([]))).StatusCode);

        using var signIn = await client.PostAsync("/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ReadField(login, "__RequestVerificationToken"),
            ["Account"] = "synthetic-admin",
            ["Password"] = password,
            ["ReturnUrl"] = "/Settings"
        }));
        Assert.Equal(HttpStatusCode.Redirect, signIn.StatusCode);
        Assert.Equal("/Settings", signIn.Headers.Location?.OriginalString);
        var settings = await client.GetStringAsync("/Settings");
        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ReadField(settings, "__RequestVerificationToken"),
            ["Values.Revision"] = ReadField(settings, "Values.Revision"),
            ["Values.PrinterInterval"] = "90",
            ["Values.TotemInterval"] = "60",
            ["Values.Timeout"] = "10",
            ["Values.Concurrency"] = "4",
            ["Values.Retention"] = "30",
            ["Values.MaxAge"] = "180",
            ["Values.Warning"] = "15",
            ["Values.Critical"] = "5",
            ["Values.PrematureReplacementAbove"] = "5"
        };
        using var updated = await client.PostAsync("/Settings", new FormUrlEncodedContent(fields));
        Assert.Equal(HttpStatusCode.Redirect, updated.StatusCode);
        Assert.Equal(90, new DeploymentSettingsFile(path).Read().PrinterInterval);
        Assert.Equal(5, new DeploymentSettingsFile(path).Read().PrematureReplacementAbove);
        Assert.Contains("Example Lab", File.ReadAllText(path));
    }

    [Fact]
    public async Task LocalDashboardOpensWithoutAnAccountAndRejectsNetworkRequests()
    {
        using var data = new TemporaryDirectory();
        await using var factory = CreateHost(data.Path, localDashboard: true);
        Task<HttpContext> Request(string path, IPAddress remote, string host = "127.0.0.1", string method = "GET") =>
            factory.Server.SendAsync(context =>
            {
                context.Connection.RemoteIpAddress = remote;
                context.Request.Host = new HostString(host);
                context.Request.Method = method;
                context.Request.Path = path;
            });

        Assert.Equal(200, (await Request("/", IPAddress.Loopback)).Response.StatusCode);
        Assert.Equal(200, (await Request("/Inventory", IPAddress.Loopback)).Response.StatusCode);
        Assert.Equal(200, (await Request("/Settings", IPAddress.IPv6Loopback, "localhost")).Response.StatusCode);
        Assert.Equal(403, (await Request("/Maintenance", IPAddress.Loopback)).Response.StatusCode);
        Assert.Equal(400, (await Request("/Inventory", IPAddress.Loopback, method: "POST")).Response.StatusCode);
        Assert.Equal(403, (await Request("/health/live", IPAddress.Parse("192.0.2.10"))).Response.StatusCode);
        Assert.Equal(403, (await Request("/", IPAddress.Loopback, "example.test")).Response.StatusCode);
        var login = await Request("/Login", IPAddress.Loopback);
        Assert.Equal(302, login.Response.StatusCode);
        Assert.Equal("/", login.Response.Headers.Location.ToString());
    }

    [Fact]
    public void EveryResourceSetHasEquivalentNonEmptyPortugueseKeys()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(directory.FullName, "FleetWatch.slnx")))
        {
            directory = directory.Parent ?? throw new InvalidOperationException("Could not find repository root.");
        }
        var path = Path.Combine(directory.FullName, "src", "FleetWatch.Web", "Resources");
        foreach (var resource in Directory.EnumerateFiles(path, "*.resx", SearchOption.AllDirectories)
            .Where(file => !file.EndsWith(".pt-BR.resx", StringComparison.Ordinal)))
        {
            var english = ReadKeys(resource);
            var portuguese = ReadKeys(resource[..^5] + ".pt-BR.resx");
            Assert.Equal(english, portuguese);
        }
    }

    [Fact]
    public void APasswordRotationOrRoleChangeInvalidatesExistingOperatorClaims()
    {
        var original = Guid.NewGuid().ToString("N");
        var initial = new ConfigurationManager();
        initial["FleetWatch:Operators:Administrator:Name"] = "synthetic-operator";
        initial["FleetWatch:Operators:Administrator:PasswordHash"] = OperatorAccounts.Hash(original);
        var accounts = new OperatorAccounts(initial);
        var authorized = accounts.Authenticate("synthetic-operator", original);
        Assert.NotNull(authorized);
        var principal = new ClaimsPrincipal(new ClaimsIdentity([
            new(ClaimTypes.Name, authorized.Name), new(ClaimTypes.Role, authorized.Role),
            new(OperatorAccounts.RevisionClaim, OperatorAccounts.Revision(authorized))
        ], "fixture"));
        Assert.True(accounts.IsCurrent(principal));
        initial["FleetWatch:Operators:Administrator:PasswordHash"] = OperatorAccounts.Hash(Guid.NewGuid().ToString("N"));
        Assert.False(new OperatorAccounts(initial).IsCurrent(principal));
        initial["FleetWatch:Operators:Administrator:PasswordHash"] = null;
        initial["FleetWatch:Operators:Viewer:Name"] = authorized.Name;
        initial["FleetWatch:Operators:Viewer:PasswordHash"] = authorized.PasswordHash;
        Assert.False(new OperatorAccounts(initial).IsCurrent(principal));
    }

    private static string[] ReadKeys(string path) => XDocument.Load(path).Root!.Elements("data").Select(element =>
    {
        Assert.False(string.IsNullOrWhiteSpace(element.Element("value")?.Value));
        return (string)element.Attribute("name")!;
    }).Order(StringComparer.Ordinal).ToArray();

    private static string ReadField(string document, string name)
    {
        var field = InputFields().Matches(document).First(match => match.Groups[1].Value == name);
        return WebUtility.HtmlDecode(field.Groups[2].Value);
    }

    [GeneratedRegex("<input[^>]*name=\"([^\"]+)\"[^>]*value=\"([^\"]*)\"[^>]*>")]
    private static partial Regex InputFields();

    private static WebApplicationFactory<Program> CreateHost(string data, string? config = null, string? hash = null,
        bool localDashboard = false) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["FleetWatch:DataDirectory"] = data,
                    ["FleetWatch:DemoMode"] = (!localDashboard).ToString(),
                    ["FleetWatch:LocalDashboard"] = localDashboard.ToString(),
                    ["FleetWatch:Monitoring:EnableLiveCollection"] = localDashboard.ToString(),
                    ["FleetWatch:Monitoring:AllowedAddresses:0"] = "192.0.2.10",
                    ["FleetWatch:Operators:Administrator:Name"] = "synthetic-admin",
                    ["FleetWatch:Operators:Administrator:PasswordHash"] = hash
                }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<DeploymentSettingsFile>();
                services.AddSingleton(new DeploymentSettingsFile(config));
            });
        });
}
