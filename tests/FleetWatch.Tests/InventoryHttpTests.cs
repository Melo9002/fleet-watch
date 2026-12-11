using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetWatch.Tests;

public sealed partial class InventoryHttpTests
{
    [Fact]
    public async Task InventoryRequiresAdminAndAntiforgery()
    {
        using var folder = new TemporaryDirectory();
        await using var factory = Configure(folder.Path);
        using var client = Client(factory);
        using var anonymous = await client.GetAsync("/Inventory");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        client.DefaultRequestHeaders.Add("X-Inventory-Test-Actor", "viewer");
        using var denied = await client.GetAsync("/Inventory?handler=Export");
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);

        client.DefaultRequestHeaders.Remove("X-Inventory-Test-Actor");
        client.DefaultRequestHeaders.Add("X-Inventory-Test-Actor", "administrator");
        using var unauthenticatedPost = new FormUrlEncodedContent(new Dictionary<string, string> { ["id"] = "demo" });
        using var invalid = await client.PostAsync("/Inventory?handler=Delete", unauthenticatedPost);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task AdminCanImportExportAddEditAndRemoveDevices()
    {
        using var folder = new TemporaryDirectory();
        await using var factory = Configure(folder.Path);
        using var client = Client(factory);
        client.DefaultRequestHeaders.Add("X-Inventory-Test-Actor", "administrator");

        var localized = WebUtility.HtmlDecode(await client.GetStringAsync("/Inventory?culture=pt-BR&ui-culture=pt-BR"));
        Assert.Contains("Inventário", localized, StringComparison.Ordinal);
        Assert.Contains("Importar CSV", localized, StringComparison.Ordinal);
        Assert.Contains("<html lang=\"pt-BR\">", localized, StringComparison.Ordinal);
        var token = Token(localized);
        using var import = new MultipartFormDataContent();
        import.Add(new StringContent(token), "__RequestVerificationToken");
        import.Add(new StringContent("id,module,category,name,address,location\r\n" +
            "clock-a,totems,clock,Example clock,192.0.2.10,Test lab", Encoding.UTF8, "text/csv"), "Upload", "demo.csv");
        using var imported = await client.PostAsync("/Inventory?handler=Import", import);
        Assert.Equal(HttpStatusCode.Redirect, imported.StatusCode);

        using var added = await Submit(client, "Save", token, new()
        {
            ["Draft.Module"] = "printers",
            ["Draft.Category"] = "printer",
            ["Draft.Name"] = "Demo printer",
            ["Draft.Address"] = "192.0.2.8",
            ["Draft.Location"] = "Test lab"
        });
        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);

        using var edited = await Submit(client, "Save", token, new()
        {
            ["Draft.Id"] = "clock-a",
            ["Draft.Module"] = "totems",
            ["Draft.Category"] = "clock",
            ["Draft.Name"] = "Renamed clock",
            ["Draft.Address"] = "192.0.2.10",
            ["Draft.Location"] = "Test lab"
        });
        Assert.Equal(HttpStatusCode.Redirect, edited.StatusCode);

        var results = await client.GetStringAsync("/Inventory?Query=Renamed");
        Assert.Contains("Renamed clock", results, StringComparison.Ordinal);
        Assert.DoesNotContain("Demo printer", results, StringComparison.Ordinal);
        using var exported = await client.GetAsync("/Inventory?handler=Export");
        Assert.Equal("text/csv", exported.Content.Headers.ContentType?.MediaType);
        Assert.Equal("fleetwatch-inventory.csv", exported.Content.Headers.ContentDisposition?.FileName?.Trim('"'));
        var csv = await exported.Content.ReadAsStringAsync();
        Assert.Contains("\"Renamed clock\"", csv, StringComparison.Ordinal);
        Assert.Contains("\"Demo printer\"", csv, StringComparison.Ordinal);

        using var unconfirmed = await Submit(client, "Delete", token, new() { ["id"] = "clock-a" });
        Assert.Equal(HttpStatusCode.OK, unconfirmed.StatusCode);
        using var removed = await Submit(client, "Delete", token, new() { ["id"] = "clock-a", ["confirmed"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, removed.StatusCode);
        Assert.DoesNotContain("Renamed clock", await client.GetStringAsync("/Inventory"), StringComparison.Ordinal);
    }

    private static WebApplicationFactory<Program> Configure(string path) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["FleetWatch:DataDirectory"] = path,
                    ["FleetWatch:DemoMode"] = "false"
                }));
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(InventoryTestAuth.SchemeName)
                    .AddScheme<AuthenticationSchemeOptions, InventoryTestAuth>(InventoryTestAuth.SchemeName, _ => { });
                services.AddAuthorizationBuilder().AddPolicy("Administrator", policy => policy
                    .AddAuthenticationSchemes(InventoryTestAuth.SchemeName)
                    .RequireClaim("inventory-test-role", "administrator"));
            });
        });

    private static HttpClient Client(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false
        });

    private static string Token(string html)
    {
        var match = VerificationToken().Match(html);
        Assert.True(match.Success, "The inventory page did not render a CSRF token.");
        return match.Groups[1].Value;
    }

    private static async Task<HttpResponseMessage> Submit(HttpClient client, string handler, string token,
        Dictionary<string, string> fields)
    {
        fields.Add("__RequestVerificationToken", token);
        using var body = new FormUrlEncodedContent(fields);
        return await client.PostAsync($"/Inventory?handler={handler}", body);
    }

    [GeneratedRegex("<input[^>]*name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex VerificationToken();

    private sealed class InventoryTestAuth(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger,
        UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        public const string SchemeName = "InventoryTest";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var actor = Request.Headers["X-Inventory-Test-Actor"].ToString();
            if (actor.Length == 0)
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity([new(ClaimTypes.Name, actor), new("inventory-test-role", actor)], SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
        }
    }
}
