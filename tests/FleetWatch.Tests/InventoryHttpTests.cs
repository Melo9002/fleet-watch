using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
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

    [Fact]
    public async Task LegacyPrinterUploadShowsCountsAndKeepsExistingPrinterOnRepeat()
    {
        using var folder = new TemporaryDirectory();
        await using var factory = Configure(folder.Path);
        using var client = Client(factory);
        client.DefaultRequestHeaders.Add("X-Inventory-Test-Actor", "administrator");
        var token = Token(await client.GetStringAsync("/Inventory"));

        async Task<HttpResponseMessage> Upload(byte[] data, bool update = false)
        {
            using var form = new MultipartFormDataContent();
            form.Add(new StringContent(token), "__RequestVerificationToken");
            form.Add(new StringContent(update ? "true" : "false"), "UpdateBySerial");
            form.Add(new ByteArrayContent(data), "Upload", "example.csv");
            return await client.PostAsync("/Inventory?handler=Import", form);
        }

        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;
        using var first = await Upload(encoding.GetBytes("IP,Número de Série,Sala / Área,Andar,Modelo Impressora\r\n" +
            "pendente,TEST-001,Recepção,Térreo,Example model"));
        Assert.Equal(HttpStatusCode.Redirect, first.StatusCode);
        Assert.EndsWith("#inventory-transfer", first.Headers.Location?.OriginalString, StringComparison.Ordinal);
        var page = WebUtility.HtmlDecode(await client.GetStringAsync("/Inventory"));
        Assert.Contains("Added 1 devices", page, StringComparison.Ordinal);
        Assert.Contains("Example model", page, StringComparison.Ordinal);

        using var second = await Upload(encoding.GetBytes("IP,Número de Série,Sala / Área,Andar,Modelo Impressora\r\n" +
            "192.0.2.48,test-001,Sala Nova,1,Other model"));
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        var repeated = WebUtility.HtmlDecode(await client.GetStringAsync("/Inventory"));
        Assert.Contains("Added 0 devices. Skipped 1", repeated, StringComparison.Ordinal);
        Assert.DoesNotContain("Other model", repeated, StringComparison.Ordinal);

        var store = factory.Services.GetRequiredService<SqliteInventory>();
        var history = factory.Services.GetRequiredService<MonitoringStore>();
        var original = Assert.Single(store.ReadAll());
        history.Record(original.Id, DateTimeOffset.UtcNow, new ProbeResult(AttemptOutcome.Observed, DeviceCondition.Healthy));
        using var update = await Upload(encoding.GetBytes("IP,Número de Série,Sala / Área,Andar,Modelo Impressora\r\n" +
            "192.0.2.48,test-001,Sala Nova,,Example model\r\n" +
            "192.0.2.49,TEST-002,Sala 2,1,Second model"), update: true);
        Assert.Equal(HttpStatusCode.Redirect, update.StatusCode);
        Assert.Contains("Added 1, updated 1, unchanged 0, conflicts skipped 0", await client.GetStringAsync("/Inventory"), StringComparison.Ordinal);
        var updated = Assert.Single(store.ReadAll(), device => device.Id == original.Id);
        Assert.Equal("192.0.2.48", updated.Address);
        Assert.Equal("Sala Nova", updated.Room);
        Assert.Equal(original.Floor, updated.Floor);
        Assert.Single(history.ReadHistory(original.Id));

        using var conflict = await Upload(encoding.GetBytes("IP,Número de Série,Sala / Área,Andar,Modelo Impressora\r\n" +
            "192.0.2.49,TEST-001,Wrong room,1,Example model"), update: true);
        Assert.Equal(HttpStatusCode.Redirect, conflict.StatusCode);
        Assert.Contains("Added 0, updated 0, unchanged 0, conflicts skipped 1", await client.GetStringAsync("/Inventory"), StringComparison.Ordinal);
        Assert.Equal(updated, Assert.Single(store.ReadAll(), device => device.Id == original.Id));

        using var invalid = await Upload(Encoding.UTF8.GetBytes("unexpected,header\nalpha,beta"));
        Assert.Equal(HttpStatusCode.OK, invalid.StatusCode);
        var rejected = await invalid.Content.ReadAsStringAsync();
        Assert.Contains("class=\"import-result\" role=\"alert\"", rejected, StringComparison.Ordinal);
        Assert.Contains("CSV header does not match", rejected, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RemoveAllPrintersChecksConfirmationSnapshotAndModuleAcrossFilters()
    {
        using var folder = new TemporaryDirectory();
        await using var factory = Configure(folder.Path);
        using var client = Client(factory);
        client.DefaultRequestHeaders.Add("X-Inventory-Test-Actor", "administrator");
        var store = factory.Services.GetRequiredService<SqliteInventory>();
        var history = factory.Services.GetRequiredService<MonitoringStore>();
        var printer = new InventoryDevice("first", "printers", "printer", "First", "", "");
        var clock = new InventoryDevice("clock", "totems", "clock", "Clock", "", "");
        Assert.True(store.InsertAll([printer, clock]));
        history.Record(printer.Id, DateTimeOffset.UtcNow, new ProbeResult(AttemptOutcome.Observed, DeviceCondition.Healthy));

        var html = await client.GetStringAsync("/Inventory?Query=Clock");
        var token = Token(html);
        Assert.Contains("Remove all printers (1)", html, StringComparison.Ordinal);
        var snapshot = SqliteInventory.PrinterSnapshot(store.ReadAll());
        Assert.Contains($"name=\"snapshot\" value=\"{snapshot}\"", html, StringComparison.Ordinal);
        using var missing = await Submit(client, "DeletePrinters", token, new() { ["snapshot"] = snapshot });
        Assert.Equal(HttpStatusCode.OK, missing.StatusCode);
        Assert.Equal(2, store.ReadAll().Count);

        Assert.True(store.InsertAll([printer with { Id = "second", Name = "Second" }]));
        using var stale = await Submit(client, "DeletePrinters", token,
            new() { ["snapshot"] = snapshot, ["confirmPrinters"] = "true" });
        Assert.Contains("printer list changed", await stale.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(3, store.ReadAll().Count);
        Assert.Contains("Remover todas as impressoras (2)",
            await client.GetStringAsync("/Inventory?culture=pt-BR&ui-culture=pt-BR"), StringComparison.Ordinal);

        using var confirmed = await Submit(client, "DeletePrinters", token,
            new() { ["snapshot"] = SqliteInventory.PrinterSnapshot(store.ReadAll()), ["confirmPrinters"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
        Assert.Equal(clock, Assert.Single(store.ReadAll()));
        Assert.Single(history.ReadHistory(printer.Id));
        Assert.False(store.InsertAll([printer]));
        var result = await client.GetStringAsync("/Inventory?culture=en&ui-culture=en");
        Assert.Contains("Printers removed from inventory: 2", result, StringComparison.Ordinal);
        Assert.DoesNotContain("handler=DeletePrinters", result, StringComparison.Ordinal);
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
