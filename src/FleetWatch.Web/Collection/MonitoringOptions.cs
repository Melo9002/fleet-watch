using FleetWatch.Web.Collection.Protocols;

namespace FleetWatch.Web.Collection;

public sealed class MonitoringOptions
{
    public bool EnableLiveCollection { get; set; }
    public int PrinterIntervalSeconds { get; set; } = 60;
    public int TotemIntervalSeconds { get; set; } = 60;
    public int TimeoutSeconds { get; set; } = 10;
    public int ConcurrencyPerModule { get; set; } = 4;
    public int RetentionDays { get; set; } = 30;
    public int PrematureReplacementAbove { get; set; } = 15;
    public string[] AllowedAddresses { get; set; } = [];

    public static MonitoringOptions Read(IConfiguration configuration)
    {
        var options = configuration.GetSection("FleetWatch:Monitoring").Get<MonitoringOptions>() ?? new();
        if (options.PrinterIntervalSeconds is < 10 or > 86400 ||
            options.TotemIntervalSeconds is < 10 or > 86400 ||
            options.TimeoutSeconds is < 1 or > 120 ||
            options.ConcurrencyPerModule is < 1 or > 16 ||
            options.RetentionDays is < 1 or > 365 ||
            options.PrematureReplacementAbove is < 0 or > 69)
        {
            throw new InvalidOperationException("FleetWatch:Monitoring contains an out-of-range value.");
        }

        if (options.AllowedAddresses.Length > 2000 || options.AllowedAddresses.Any(address => !ProbeTarget.TryParse(address, out _)))
        {
            throw new InvalidOperationException("FleetWatch:Monitoring:AllowedAddresses accepts up to 2000 exact unicast IP addresses.");
        }

        if (options.EnableLiveCollection && options.AllowedAddresses.Length == 0)
        {
            throw new InvalidOperationException("Live collection requires an explicit address allowlist.");
        }

        options.AllowedAddresses = options.AllowedAddresses.Select(address => System.Net.IPAddress.Parse(address).ToString())
            .Distinct(StringComparer.Ordinal).ToArray();
        return options;
    }
}
