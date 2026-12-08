namespace FleetWatch.Core.Modules.Printers;

public static class PrinterModule
{
    public const string Id = "printers";
    public const string Category = "printer";
}

public sealed record PrinterObservation(int? ReachabilityLatencyMs, IReadOnlyList<SupplyReading> Supplies);

// Missing percentage is a missing reading. Zero is a measured empty supply.
public sealed record SupplyReading(string Supply, int? Percent);
