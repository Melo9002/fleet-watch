using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using FleetWatch.Storage;
using FleetWatch.Web.Branding;
using FleetWatch.Web.Collection;
using FleetWatch.Web.Collection.Protocols;
using FleetWatch.Web.Configuration;
using FleetWatch.Web.Demo;
using FleetWatch.Web.Maintenance;
using FleetWatch.Web.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Hosting.WindowsServices;

if (args is ["--portable"] or ["--portable-no-browser"] or ["--portable-stop"])
{
    new PortableSession(args[0] == "--portable").Run(args[0] == "--portable-stop", RunServer);
}
else
{
    RunServer(args, null);
}

static void RunServer(string[] args, PortableSession? portable)
{
    var launchArgs = args.ToList();
    var deploymentFile = Environment.GetEnvironmentVariable("FLEETWATCH_CONFIG");
    var deploymentFlag = launchArgs.IndexOf("--deployment-config");
    if (deploymentFlag >= 0)
    {
        if (deploymentFlag + 1 >= launchArgs.Count || launchArgs.Count(arg => arg == "--deployment-config") != 1 ||
            !Path.IsPathFullyQualified(launchArgs[deploymentFlag + 1]))
        {
            throw new ArgumentException("Supply one absolute path after --deployment-config.");
        }
        deploymentFile = launchArgs[deploymentFlag + 1];
        launchArgs.RemoveRange(deploymentFlag, 2);
    }
    args = launchArgs.ToArray();
    var administrativeMode = args.FirstOrDefault() is "--hash-password" or "--backup" or "--restore";
    var builder = WebApplication.CreateBuilder(new WebApplicationOptions
    {
        Args = administrativeMode ? [] : args,
        ContentRootPath = portable != null || WindowsServiceHelpers.IsWindowsService() ? AppContext.BaseDirectory : null
    });
    FleetWatchSettings.AddDeploymentFile(builder.Configuration, deploymentFile);
    builder.Configuration.AddEnvironmentVariables();
    if (administrativeMode)
    {
        Environment.ExitCode = AdminCommands.Run(args, builder.Configuration);
        return;
    }
    builder.Configuration.AddCommandLine(args);
    if (string.IsNullOrEmpty(builder.Configuration["urls"]) && !builder.Configuration.GetSection("Kestrel:Endpoints").Exists())
    {
        builder.WebHost.UseUrls("http://localhost:5078");
    }
    portable?.Configure(builder);
    builder.Host.UseWindowsService(service => service.ServiceName = "FleetWatch");

    builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
    builder.Services.AddRazorPages();
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie(cookie =>
        {
            cookie.LoginPath = "/Login";
            cookie.AccessDeniedPath = "/Login";
            cookie.Cookie.Name = "FleetWatch.Session";
            cookie.Cookie.HttpOnly = true;
            cookie.Cookie.SameSite = SameSiteMode.Strict;
            cookie.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
            cookie.Events.OnValidatePrincipal = async context =>
            {
                var currentAccounts = context.HttpContext.RequestServices.GetRequiredService<OperatorAccounts>();
                if (context.Principal is null || !currentAccounts.IsCurrent(context.Principal))
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                }
            };
            cookie.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "text/plain; charset=utf-8";
                var text = context.HttpContext.RequestServices.GetRequiredService<Microsoft.Extensions.Localization.IStringLocalizer<FleetWatch.Web.UiText>>();
                return context.Response.WriteAsync(text["AccessDenied"].Value);
            };
            cookie.ExpireTimeSpan = TimeSpan.FromHours(8);
        });
    builder.Services.AddAuthorization(options =>
    {
        options.AddPolicy("Administrator", policy => policy.RequireRole("Administrator"));
        options.AddPolicy("MaintenanceOperator", policy => policy.RequireRole("MaintenanceOperator"));
    });
    builder.Services.AddRateLimiter(options => options.AddPolicy("Login", context =>
        RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "local",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }))
        .RejectionStatusCode = StatusCodes.Status429TooManyRequests);
    builder.Services.AddSingleton<OperatorAccounts>();
    builder.Services.AddSingleton(new DeploymentSettingsFile(deploymentFile));
    builder.Services.AddSingleton(TimeProvider.System);
    builder.Services.AddSingleton(services => FleetWatchSettings.Read(services.GetRequiredService<IConfiguration>()));
    builder.Services.AddSingleton(services => MonitoringOptions.Read(services.GetRequiredService<IConfiguration>()));
    builder.Services.AddSingleton(services => BrandingResolver.Resolve(services.GetRequiredService<FleetWatchSettings>().Branding));
    builder.Services.AddSingleton(services =>
    {
        var settings = services.GetRequiredService<FleetWatchSettings>();
        var environment = services.GetRequiredService<IWebHostEnvironment>();
        var path = settings.DemoMode ? Path.Combine(environment.ContentRootPath, "Demo", "devices.json") : null;
        return DemoCatalog.Load(path, services.GetRequiredService<TimeProvider>().GetUtcNow());
    });
    builder.Services.AddSingleton(services => new SqliteInventory(services.GetRequiredService<FleetWatchSettings>().DatabasePath));
    builder.Services.AddSingleton(services => new MonitoringStore(services.GetRequiredService<FleetWatchSettings>().DatabasePath));
    builder.Services.AddSingleton<DemoTelemetry>();
    builder.Services.AddHostedService<CollectionRunner>();
    builder.Services.AddFleetWatchProtocolProbes(builder.Configuration.GetSection("FleetWatch:Protocols"));
    builder.Services.AddStationMaintenance();

    var app = builder.Build();
    var settings = app.Services.GetRequiredService<FleetWatchSettings>();
    var monitoring = app.Services.GetRequiredService<MonitoringOptions>();
    var accounts = app.Services.GetRequiredService<OperatorAccounts>();
    _ = app.Services.GetRequiredService<MaintenanceSettings>();
    if (!settings.LocalDashboard && !settings.DemoMode && monitoring.EnableLiveCollection && !accounts.HasAccounts)
    {
        throw new InvalidOperationException("Live collection requires configured operator access.");
    }
    Directory.CreateDirectory(settings.DataDirectory);
    using var instance = portable == null ? AdminCommands.LockDatabase(settings) : portable.Acquire(settings);
    if (instance == null) return;
    using var instanceRelease = app.Lifetime.ApplicationStopped.Register(instance.Dispose);
    app.Services.GetRequiredService<SqliteInventory>().Initialize(app.Services.GetRequiredService<DemoCatalog>().Inventory);
    app.Services.GetRequiredService<MonitoringStore>().Migrate();
    if (settings.DemoMode)
    {
        app.Services.GetRequiredService<DemoTelemetry>().Seed(app.Services.GetRequiredService<TimeProvider>().GetUtcNow());
    }

    string[] supportedCultures = ["en", "pt-BR"];
    app.UseRequestLocalization(new RequestLocalizationOptions()
        .SetDefaultCulture("en")
        .AddSupportedCultures(supportedCultures)
        .AddSupportedUICultures(supportedCultures));
    app.Use(async (context, next) =>
    {
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Headers.ContentSecurityPolicy =
            "default-src 'self'; img-src 'self'; style-src 'self' 'unsafe-inline'; object-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'self'";
        context.Response.Headers.CacheControl = "no-store";
        await next(context);
    });
    if (settings.LocalDashboard)
    {
        app.Use(async (context, next) =>
        {
            var host = context.Request.Host.Host.Trim('[', ']');
            var localHost = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ||
                (IPAddress.TryParse(host, out var hostAddress) && IPAddress.IsLoopback(hostAddress));
            if (context.Connection.RemoteIpAddress is not { } client || !IPAddress.IsLoopback(client) || !localHost)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            if (context.Request.Path == "/Login")
            {
                context.Response.Redirect("/");
                return;
            }

            await next(context);
        });
    }
    app.Use(async (context, next) =>
    {
        if (supportedCultures.Contains(context.Request.Query["culture"].ToString(), StringComparer.Ordinal))
        {
            var culture = context.Request.Query["culture"].ToString();
            context.Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName,
                CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(culture)),
                new CookieOptions
                {
                    Expires = DateTimeOffset.UtcNow.AddYears(1),
                    HttpOnly = true,
                    SameSite = SameSiteMode.Lax,
                    Secure = context.Request.IsHttps
                });
        }

        await next(context);
    });
    app.UseStaticFiles();
    app.UseRouting();
    app.UseRateLimiter();
    app.UseAuthentication();
    app.Use(async (context, next) =>
    {
        if (settings.LocalDashboard)
        {
            context.User = new ClaimsPrincipal(new ClaimsIdentity(
                [new(ClaimTypes.Name, "local-operator"), new(ClaimTypes.Role, "Administrator")], "LocalDashboard"));
            await next(context);
            return;
        }

        var loopback = context.Connection.RemoteIpAddress is { } address
            ? IPAddress.IsLoopback(address)
            : app.Environment.IsEnvironment("Testing");
        if (!context.Request.IsHttps && !loopback &&
            (accounts.HasAccounts || !settings.DemoMode))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        if (!settings.DemoMode && (accounts.HasAccounts || !loopback || monitoring.EnableLiveCollection) &&
            context.User.Identity?.IsAuthenticated != true &&
            context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is null)
        {
            await context.ChallengeAsync();
            return;
        }

        await next(context);
    });
    app.UseAuthorization();
    app.MapGet("/branding/logo", (ResolvedBranding branding) => branding.Logo is { } logo
        ? Results.File(logo, "image/png")
        : Results.NotFound());
    app.MapGet("/health/live", () => Results.Ok(new { status = "running" })).AllowAnonymous();
    app.MapGet("/license", () => Results.File(Path.Combine(AppContext.BaseDirectory, "LICENSE"), "text/plain; charset=utf-8"))
        .AllowAnonymous();
    app.MapGet("/health/ready", (MonitoringStore store, TimeProvider clock) =>
    {
        var runs = store.ReadCollectors();
        var ready = settings.DemoMode || !monitoring.EnableLiveCollection ||
            CollectionHealth.Ready(runs, monitoring, clock.GetUtcNow());
        return Results.Json(new { status = ready ? "ready" : "collector-unavailable", synthetic = settings.DemoMode },
            statusCode: ready ? 200 : 503);
    }).AllowAnonymous();
    app.MapRazorPages();
    if (portable == null) app.Run();
    else portable.Serve(app, settings.DemoMode);
}

public partial class Program;
