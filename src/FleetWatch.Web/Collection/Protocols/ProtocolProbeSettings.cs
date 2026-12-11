using FleetWatch.Core.Monitoring;

namespace FleetWatch.Web.Collection.Protocols;

public sealed class ProtocolProbeSettings
{
    public int ReachabilityTimeoutMilliseconds { get; set; } = 1000;
    public int InventoryQueryTimeoutSeconds { get; set; } = 8;
    public int SnmpPort { get; set; } = 161;
    public int SupplyWarningPercent { get; set; } = 15;
    public int SupplyCriticalPercent { get; set; } = 5;

    public Dictionary<string, TotemCheckProfile> TotemProfiles { get; set; } = DefaultProfiles();

    internal static ProtocolProbeSettings Read(IConfigurationSection configuration)
    {
        // A configured category replaces its default profile, including its process list.
        var settings = new ProtocolProbeSettings { TotemProfiles = new(StringComparer.OrdinalIgnoreCase) };
        configuration.Bind(settings);
        foreach (var profile in DefaultProfiles())
        {
            settings.TotemProfiles.TryAdd(profile.Key, profile.Value);
        }

        settings.Validate();
        return settings;
    }

    private static Dictionary<string, TotemCheckProfile> DefaultProfiles() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["totem"] = new() { InspectSession = true, ExpectedProcesses = ["chrome.exe", "msedge.exe", "firefox.exe"] },
        ["panel"] = new() { ExpectedProcesses = ["chrome.exe", "msedge.exe", "firefox.exe"] },
        ["clock"] = new()
    };

    public void Validate()
    {
        if (ReachabilityTimeoutMilliseconds is < 100 or > 10000 ||
            InventoryQueryTimeoutSeconds is < 1 or > 60 || SnmpPort is < 1 or > 65535 ||
            SupplyCriticalPercent is < 0 or > 100 || SupplyWarningPercent < SupplyCriticalPercent ||
            SupplyWarningPercent > 100)
        {
            throw new InvalidOperationException("Invalid collector timeouts, SNMP port, or supply thresholds.");
        }

        if (TotemProfiles.Count > 64 || TotemProfiles.Any(entry => !IsBounded(entry.Key) || entry.Value is null ||
            entry.Value.ExpectedProcesses.Length > 32 ||
            entry.Value.ExpectedProcesses.Any(name => !IsBounded(name)) ||
            (entry.Value.ExpectedPrinterQueue is { } queue && !IsBounded(queue))))
        {
            throw new InvalidOperationException("Invalid totem check profiles or expected component names.");
        }
    }

    private static bool IsBounded(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 128 && !value.Any(char.IsControl);
}

public sealed class TotemCheckProfile
{
    public bool InspectSession { get; set; }
    public string[] ExpectedProcesses { get; set; } = [];
    public string? ExpectedPrinterQueue { get; set; }

    public bool RequiresInspection =>
        InspectSession || ExpectedProcesses.Length > 0 || ExpectedPrinterQueue is not null;
}

public static class ProtocolServiceCollectionExtensions
{
    public static IServiceCollection AddFleetWatchProtocolProbes(this IServiceCollection services,
        IConfigurationSection configuration)
    {
        services.AddSingleton(_ => ProtocolProbeSettings.Read(configuration));
        services.AddSingleton<IReachabilityProbe, IcmpReachabilityProbe>();
        services.AddSingleton<IPrinterMibReader, SnmpPrinterMibReader>();
        services.AddSingleton<IWindowsStationInspector, WindowsStationInspector>();
        services.AddSingleton<IMonitorProbe, PrinterProtocolProbe>();
        services.AddSingleton<IMonitorProbe, TotemProtocolProbe>();
        return services;
    }
}
