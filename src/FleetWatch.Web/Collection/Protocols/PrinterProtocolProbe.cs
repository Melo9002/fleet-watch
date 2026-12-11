using System.Text.Json;
using FleetWatch.Core.Modules.Printers;
using FleetWatch.Core.Monitoring;

namespace FleetWatch.Web.Collection.Protocols;

public sealed record SupplyMeasurement(string Key, int? Percent, string State, string? InstanceId, int? Capacity);

public sealed class PrinterProtocolProbe(IReachabilityProbe reachability, IPrinterMibReader reader,
    ProtocolProbeSettings settings) : IMonitorProbe
{
    private static readonly string[] SupplyKeys = ["Black", "Cyan", "Magenta", "Yellow", "ImagingUnit"];
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Module => PrinterModule.Id;

    public async Task<ProbeResult> CollectAsync(InventoryDevice device, CancellationToken cancellationToken)
    {
        if (!ProbeTarget.TryParse(device.Address, out var address))
        {
            return new(AttemptOutcome.Error, DeviceCondition.Unknown, "InvalidTarget");
        }

        var pingTask = reachability.CheckAsync(address, cancellationToken);
        var mibTask = reader.ReadAsync(address, cancellationToken);
        await Task.WhenAll(pingTask, mibTask);
        var ping = await pingTask;
        var mib = await mibTask;
        if (mib.Outcome != AttemptOutcome.Observed)
        {
            return new(mib.Outcome, DeviceCondition.Unknown, mib.Reason, ping.LatencyMs,
                JsonSerializer.SerializeToElement(new { reachability = ping.Status }, Json));
        }

        var supplies = Normalize(mib.Supplies);
        var lowest = supplies.Where(supply => supply.Percent.HasValue).Min(supply => supply.Percent);
        var (condition, reason) = lowest switch
        {
            int percent when percent <= settings.SupplyCriticalPercent => (DeviceCondition.Failed, "SupplyCritical"),
            int percent when percent <= settings.SupplyWarningPercent => (DeviceCondition.Attention, "SupplyWarning"),
            null when mib.Supplies.Any(row => row.Class != 4 && (row.SupplyType is 3 or 21) && Classify(row) is null) =>
                (DeviceCondition.Unknown, "SupplyIdentityUnknown"),
            null when supplies.All(supply => supply.State == "Unsupported") =>
                (DeviceCondition.Unknown, "PrinterMibUnsupported"),
            null => (DeviceCondition.Unknown, "SupplyReadingUnknown"),
            _ when supplies.Any(supply => supply.State == "Unknown") => (DeviceCondition.Unknown, "SupplyReadingUnknown"),
            _ => (DeviceCondition.Healthy, "SupplyLevelsObserved")
        };

        return new(AttemptOutcome.Observed, condition, reason, ping.LatencyMs,
            JsonSerializer.SerializeToElement(new { reachability = ping.Status, supplies, mib.UptimeTicks }, Json));
    }

    public static SupplyMeasurement[] Normalize(IReadOnlyList<PrinterMibSupply> rows)
    {
        var candidates = rows.Where(row => row.Class != 4 && row.SupplyType is 3 or 9 or 21)
            .Select(row => (Row: row, Key: Classify(row))).ToArray();

        return SupplyKeys.Select(key =>
        {
            var matching = candidates.Where(candidate => candidate.Key == key)
                .Select(candidate => (candidate.Row, Percent: NormalizePercent(candidate.Row)))
                .OrderBy(candidate => candidate.Percent ?? int.MaxValue)
                .ThenBy(candidate => candidate.Row.InstanceId, StringComparer.Ordinal)
                .ToArray();
            if (matching.Length == 0)
            {
                return new SupplyMeasurement(key, null, "Unsupported", null, null);
            }

            var (row, percent) = matching[0];
            return new SupplyMeasurement(key, percent, percent.HasValue ? "Measured" : "Unknown",
                row.InstanceId, row.Capacity > 0 ? row.Capacity : null);
        }).ToArray();
    }

    private static int? NormalizePercent(PrinterMibSupply row)
    {
        if (row.Level is not int level || level < 0)
        {
            return null;
        }

        if (row.Unit == 19)
        {
            return level <= 100 ? level : null;
        }

        return row.Unit is > 2 and < 19 && row.Capacity is int max && max > 0 && level <= max
            ? (int)(((long)level * 100 + max / 2) / max)
            : null;
    }

    private static string? Classify(PrinterMibSupply row)
    {
        if (row.SupplyType == 9)
        {
            return "ImagingUnit";
        }

        return DetectColor(row.Colorant) ?? DetectColor(row.Description);
    }

    private static string? DetectColor(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var words = text.Split([' ', '/', '-', '_', '.', ',', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        foreach (var word in words)
        {
            var key = word.ToUpperInvariant() switch
            {
                "BLACK" or "PRETO" or "K" or "BK" => "Black",
                "CYAN" or "CIANO" or "C" => "Cyan",
                "MAGENTA" or "M" => "Magenta",
                "YELLOW" or "AMARELO" or "Y" => "Yellow",
                _ => null
            };
            if (key is not null)
            {
                return key;
            }
        }

        return null;
    }
}
