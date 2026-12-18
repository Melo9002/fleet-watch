using System.Text.Json;
using FleetWatch.Core.Monitoring;

namespace FleetWatch.Core.Modules.Printers;

public static class ReplacementRule
{
    public static IEnumerable<string> SuspectedSupplies(ProbeResult previous, ProbeResult current, int prematureAbove = 15) =>
        Candidates(previous, current).Where(item => item.Previous > prematureAbove).Select(item => item.Supply);

    public static IEnumerable<string> AcceptableSupplies(ProbeResult previous, ProbeResult current, int prematureAbove) =>
        Candidates(previous, current).Where(item => item.Previous <= prematureAbove).Select(item => item.Supply);

    private static IEnumerable<(string Supply, long Previous)> Candidates(ProbeResult previous, ProbeResult current)
    {
        if (previous.Outcome != AttemptOutcome.Observed || current.Outcome != AttemptOutcome.Observed ||
            previous.Metrics is not { ValueKind: JsonValueKind.Object } before ||
            current.Metrics is not { ValueKind: JsonValueKind.Object } after ||
            !before.TryGetProperty("uptimeTicks", out var oldTicks) ||
            !after.TryGetProperty("uptimeTicks", out var newTicks) ||
            !ReadInteger(oldTicks, out var oldUptime) || !ReadInteger(newTicks, out var newUptime) ||
            newUptime < oldUptime ||
            !before.TryGetProperty("supplies", out var oldSupplies) || oldSupplies.ValueKind != JsonValueKind.Array ||
            !after.TryGetProperty("supplies", out var newSupplies) || newSupplies.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var next in newSupplies.EnumerateArray())
        {
            if (!TrySupply(next, out var key, out var instance, out var capacity, out var percent))
            {
                continue;
            }

            var previousMatches = oldSupplies.EnumerateArray().Where(value =>
                TrySupply(value, out var priorKey, out var priorId, out var priorCapacity, out _) &&
                priorKey == key && priorId == instance && priorCapacity == capacity).Take(2).ToArray();
            if (previousMatches.Length == 1 &&
                TrySupply(previousMatches[0], out _, out _, out _, out var oldPercent) &&
                percent >= 80 && percent - oldPercent >= 30)
            {
                yield return (key!, oldPercent);
            }
        }
    }

    private static bool ReadInteger(JsonElement value, out long number)
    {
        number = 0;
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out number);
    }

    private static bool TrySupply(JsonElement value, out string? key, out string? id, out long capacity, out long percent)
    {
        key = id = null;
        capacity = percent = 0;
        if (value.ValueKind != JsonValueKind.Object ||
            !value.TryGetProperty("key", out var name) || name.ValueKind != JsonValueKind.String ||
            !value.TryGetProperty("instanceId", out var index) || index.ValueKind is not (JsonValueKind.Number or JsonValueKind.String) ||
            !value.TryGetProperty("capacity", out var max) || !ReadInteger(max, out capacity) || capacity <= 0 ||
            !value.TryGetProperty("percent", out var level) || !ReadInteger(level, out percent) || percent is < 0 or > 100)
        {
            return false;
        }

        key = name.GetString();
        id = index.ToString();
        return key is "Black" or "Cyan" or "Magenta" or "Yellow" or "ImagingUnit";
    }
}
