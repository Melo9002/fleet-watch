using System.Net;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using FleetWatch.Web.Maintenance;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FleetWatch.Tests;

public sealed partial class MaintenancePageTests
{
    [Fact]
    public async Task SignedOutAndReadOnlyUsersCannotOpenMaintenance()
    {
        using var directory = new TemporaryDirectory();
        using var factory = CreateFactory(directory.Path);
        using var client = CreateClient(factory);
        using var signedOut = await client.GetAsync("/Maintenance");
        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
        client.DefaultRequestHeaders.Add("X-Test-Role", "reader");
        using var readOnly = await client.GetAsync("/Maintenance");
        Assert.Equal(HttpStatusCode.Forbidden, readOnly.StatusCode);
        using var post = await client.PostAsync("/Maintenance", new FormUrlEncodedContent(new Dictionary<string, string>()));
        Assert.Equal(HttpStatusCode.Forbidden, post.StatusCode);
    }

    [Fact]
    public async Task AuthorizedPostRequiresAntiforgeryAndCreatesOneVerifiableSyntheticRestart()
    {
        using var directory = new TemporaryDirectory();
        using var factory = CreateFactory(directory.Path);
        using var client = CreateClient(factory);
        client.DefaultRequestHeaders.Add("X-Test-Role", "operator");
        var page = await client.GetStringAsync("/Maintenance?targetId=demo-totem-a&culture=en");
        var token = ReadField("token", page);
        var post = new Dictionary<string, string>
        {
            ["token"] = token,
            ["confirmedName"] = "TOTEM-DEMO-A"
        };
        using var unavailable = await client.PostAsync("/Maintenance", new FormUrlEncodedContent(post));
        Assert.Equal(HttpStatusCode.BadRequest, unavailable.StatusCode);
        Assert.Empty(factory.Services.GetRequiredService<RestartAudit>().ReadRecent());

        post["__RequestVerificationToken"] = ReadField("__RequestVerificationToken", page);
        using var response = await client.PostAsync("/Maintenance", new FormUrlEncodedContent(post));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var operation = Assert.Single(factory.Services.GetRequiredService<RestartAudit>().ReadRecent());
        Assert.Equal(RestartMode.Synthetic, operation.Mode);
        Assert.Equal(RestartStatus.Verified, operation.Status);

        var history = WebUtility.HtmlDecode(await client.GetStringAsync($"/Maintenance?culture=pt-BR&history={operation.Id}"));
        Assert.Contains("lang=\"pt-BR\"", history, StringComparison.Ordinal);
        Assert.Contains("Verificado em simulação", history, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NonDemoMaintenanceRejectsRemoteCleartextEvenWithTheOperatorRole()
    {
        using var directory = new TemporaryDirectory();
        using var factory = CreateFactory(directory.Path, demoMode: false);
        using var client = CreateClient(factory);
        client.DefaultRequestHeaders.Add("X-Test-Role", "operator");
        using var cleartext = await client.GetAsync("http://example.invalid/Maintenance");
        Assert.Equal(HttpStatusCode.Forbidden, cleartext.StatusCode);
        var encrypted = await client.GetStringAsync("https://example.invalid/Maintenance?culture=en");
        Assert.Contains("Station restarts are disabled.", encrypted, StringComparison.Ordinal);
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) => factory.CreateClient(new()
    {
        AllowAutoRedirect = false
    });

    private static WebApplicationFactory<Program> CreateFactory(string directory, bool demoMode = true) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, configuration) =>
                configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["FleetWatch:DataDirectory"] = directory,
                    ["FleetWatch:DemoMode"] = demoMode.ToString(),
                    ["FleetWatch:Maintenance:EnableSyntheticRestart"] = "true"
                }));
            builder.ConfigureTestServices(services =>
            {
                services.AddAuthentication(options =>
                    {
                        options.DefaultAuthenticateScheme = HeaderAuthentication.SchemeName;
                        options.DefaultChallengeScheme = HeaderAuthentication.SchemeName;
                        options.DefaultForbidScheme = HeaderAuthentication.SchemeName;
                    }).AddScheme<AuthenticationSchemeOptions, HeaderAuthentication>(HeaderAuthentication.SchemeName, _ => { });
                services.AddAuthorization(options => options.AddPolicy("MaintenanceOperator", policy =>
                    policy.RequireAuthenticatedUser().RequireRole("operator")));
            });
        });

    private static string ReadField(string field, string html)
    {
        foreach (Match input in Inputs().Matches(html))
        {
            if (input.Value.Contains($"name=\"{field}\"", StringComparison.Ordinal))
            {
                var value = ValueAttribute().Match(input.Value);
                Assert.True(value.Success);
                return WebUtility.HtmlDecode(value.Groups[1].Value);
            }
        }

        throw new InvalidOperationException($"Input {field} not found.");
    }

    [GeneratedRegex("<input\\b[^>]*>")]
    private static partial Regex Inputs();

    [GeneratedRegex("\\bvalue=\"([^\"]+)\"")]
    private static partial Regex ValueAttribute();

    private sealed class HeaderAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
        ILoggerFactory loggerFactory, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
    {
        public const string SchemeName = "MaintenanceWorkflowTest";

        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue("X-Test-Role", out var role))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var identity = new ClaimsIdentity(
                [new(ClaimTypes.NameIdentifier, "tester"), new(ClaimTypes.Role, role.ToString())], SchemeName);
            return Task.FromResult(AuthenticateResult.Success(new(new(identity), SchemeName)));
        }
    }
}
