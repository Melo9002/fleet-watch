using FleetWatch.Storage;
using FleetWatch.Web.Branding;
using FleetWatch.Web.Configuration;
using FleetWatch.Web.Demo;

var builder = WebApplication.CreateBuilder(args);
FleetWatchSettings.AddDeploymentFile(builder.Configuration, Environment.GetEnvironmentVariable("FLEETWATCH_CONFIG"));
builder.Configuration.AddEnvironmentVariables();
builder.Configuration.AddCommandLine(args);

builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
builder.Services.AddRazorPages();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton(services => FleetWatchSettings.Read(services.GetRequiredService<IConfiguration>()));
builder.Services.AddSingleton(services => BrandingResolver.Resolve(services.GetRequiredService<FleetWatchSettings>().Branding));
builder.Services.AddSingleton(services =>
{
    var settings = services.GetRequiredService<FleetWatchSettings>();
    var environment = services.GetRequiredService<IWebHostEnvironment>();
    var path = settings.DemoMode ? Path.Combine(environment.ContentRootPath, "Demo", "devices.json") : null;
    return DemoCatalog.Load(path, services.GetRequiredService<TimeProvider>().GetUtcNow());
});
builder.Services.AddSingleton(services => new SqliteInventory(services.GetRequiredService<FleetWatchSettings>().DatabasePath));

var app = builder.Build();
var settings = app.Services.GetRequiredService<FleetWatchSettings>();
Directory.CreateDirectory(settings.DataDirectory);
app.Services.GetRequiredService<SqliteInventory>().Initialize(app.Services.GetRequiredService<DemoCatalog>().Inventory);

string[] supportedCultures = ["en", "pt-BR"];
app.UseRequestLocalization(new RequestLocalizationOptions()
    .SetDefaultCulture("en")
    .AddSupportedCultures(supportedCultures)
    .AddSupportedUICultures(supportedCultures));
app.UseStaticFiles();
app.MapGet("/branding/logo", (ResolvedBranding branding) => branding.Logo is { } logo
    ? Results.File(logo, "image/png")
    : Results.NotFound());
app.MapRazorPages();
app.Run();

public partial class Program;
