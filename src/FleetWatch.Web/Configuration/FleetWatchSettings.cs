namespace FleetWatch.Web.Configuration;

public sealed class FleetWatchSettings
{
    public static readonly string DefaultDataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FleetWatch");

    public string DataDirectory { get; set; } = DefaultDataDirectory;
    public bool DemoMode { get; set; } = true;
    public bool LocalDashboard { get; set; }
    public int StaleAfterSeconds { get; set; } = 180;
    public BrandingSettings Branding { get; set; } = new();

    public string DatabasePath => Path.Combine(DataDirectory, DemoMode ? "demo.db" : "inventory.db");

    public static void AddDeploymentFile(ConfigurationManager configuration, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        if (!Path.IsPathFullyQualified(path))
        {
            throw new InvalidOperationException("FLEETWATCH_CONFIG must be an absolute JSON file path.");
        }

        configuration.AddJsonFile(path, optional: false, reloadOnChange: false);
    }

    public static FleetWatchSettings Read(IConfiguration configuration)
    {
        var settings = configuration.GetSection("FleetWatch").Get<FleetWatchSettings>() ?? new();
        if (string.IsNullOrWhiteSpace(settings.DataDirectory) || !Path.IsPathFullyQualified(settings.DataDirectory))
        {
            throw new InvalidOperationException("FleetWatch:DataDirectory must be an absolute directory path.");
        }

        if (settings.StaleAfterSeconds is < 30 or > 86400)
        {
            throw new InvalidOperationException("FleetWatch:StaleAfterSeconds must be between 30 and 86400.");
        }

        return settings;
    }
}

public sealed class BrandingSettings
{
    public string? OrganizationName { get; set; }
    public string? LogoPath { get; set; }
    public string? AccentColor { get; set; }
}
