using System.Text.Json;
using FleetWatch.Core.Modules.Printers;
using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;

namespace FleetWatch.Web.Demo;

public sealed class DemoTelemetry(DemoCatalog catalog, MonitoringStore store)
{
    private static readonly TimeSpan Freshness = TimeSpan.FromMinutes(3);

    public void Seed(DateTimeOffset now)
    {
        if (store.ReadCollectors().Count == 0)
        {
            store.WriteCollector(new(PrinterModule.Id, now.AddSeconds(-35), now.AddSeconds(-30), 5, 1, null, true));
            store.WriteCollector(new(Core.Modules.Totems.TotemModule.Id, now.AddMinutes(-8), now.AddMinutes(-7),
                0, 0, "RunFailed", true));
        }

        var devices = catalog.Inventory.ToArray();
        var snapshots = store.ReadSnapshots(devices.Select(device => device.Id));
        foreach (var device in devices.Where(device => snapshots[device.Id].LastAttempt is null))
        {
            var summary = catalog.Summarize(device, now, Freshness);
            if (summary.LastSuccess is { } success)
            {
                for (var index = 5; index >= 1; index--)
                {
                    var earlier = success.AddMinutes(-5 * index);
                    var percentage = device.Id == "demo-printer-replaced" ? 31 + index : (int?)null;
                    var sample = ToResult(summary, earlier, percentage);
                    store.Record(device.Id, earlier, sample,
                        device.Module == PrinterModule.Id ? (a, b) => ReplacementRule.SuspectedSupplies(a, b) : null);
                }

                if (device.Id == "demo-totem-recovered")
                {
                    store.Record(device.Id, success.AddSeconds(-25),
                        new(AttemptOutcome.Observed, DeviceCondition.Failed, "PrinterQueueUnavailable"));
                }

                store.Record(device.Id, success, ToResult(summary, success),
                    device.Module == PrinterModule.Id ? (a, b) => ReplacementRule.SuspectedSupplies(a, b) : null);
            }

            if (summary.LastAttempt is { Outcome: not AttemptOutcome.Observed } failure)
            {
                store.Record(device.Id, failure.At, Failed(failure.Outcome));
            }
        }
    }

    public ProbeResult Sample(InventoryDevice device, DateTimeOffset at)
    {
        var summary = catalog.Summarize(device, at, Freshness);
        if (summary.LastAttempt is { Outcome: not AttemptOutcome.Observed } failure)
        {
            return Failed(failure.Outcome);
        }

        if (summary.LastSuccess is null)
        {
            return new(AttemptOutcome.Error, DeviceCondition.Unknown, "NoSyntheticProfile");
        }

        return ToResult(summary, at);
    }

    private static ProbeResult Failed(AttemptOutcome outcome) =>
        new(outcome, DeviceCondition.Unknown, outcome == AttemptOutcome.AccessDenied ? "AccessDenied" : "CollectionTimeout",
            Metrics: JsonSerializer.SerializeToElement(new { reachability = outcome == AttemptOutcome.AccessDenied ? "Reachable" : "NoReply" }));

    private static ProbeResult ToResult(DeviceSummary summary, DateTimeOffset at, int? supplyOverride = null)
    {
        if (summary.Condition == DeviceCondition.Failed && summary.Printer is { ReachabilityLatencyMs: null })
        {
            return new(AttemptOutcome.Observed, DeviceCondition.Failed, "NetworkUnreachable",
                Metrics: JsonSerializer.SerializeToElement(new { reachability = "Unreachable" }));
        }

        if (summary.Printer is { } printer)
        {
            var percentage = supplyOverride ?? printer.Supplies.FirstOrDefault()?.Percent;
            var metrics = JsonSerializer.SerializeToElement(new
            {
                uptimeTicks = at.ToUnixTimeSeconds() * 100,
                reachability = "Reachable",
                supplies = new[]
                {
                    new { key = "Black", instanceId = "1-1", capacity = 100, percent = percentage,
                        state = percentage.HasValue ? "Measured" : "Unknown" }
                }
            });
            var condition = percentage switch
            {
                null => DeviceCondition.Unknown,
                <= 5 => DeviceCondition.Failed,
                <= 15 => DeviceCondition.Attention,
                _ => DeviceCondition.Healthy
            };
            return new(AttemptOutcome.Observed, condition, condition switch
            {
                DeviceCondition.Attention => "SupplyWarning",
                DeviceCondition.Failed => "SupplyCritical",
                DeviceCondition.Unknown => "SupplyUnavailable",
                _ => null
            }, printer.ReachabilityLatencyMs, metrics);
        }

        if (summary.Totem is { } totem)
        {
            var metrics = JsonSerializer.SerializeToElement(new
            {
                reachability = "Reachable",
                session = totem.Session.ToString(),
                application = totem.Application.ToString(),
                printerQueue = totem.PrinterQueue.ToString()
            });
            var reason = totem.Session == Core.Modules.Totems.ComponentState.Absent ? "SessionAbsent" :
                totem.Application == Core.Modules.Totems.ComponentState.Absent ? "ApplicationAbsent" :
                totem.PrinterQueue == Core.Modules.Totems.ComponentState.Absent ? "PrinterQueueUnavailable" : null;
            return new(AttemptOutcome.Observed, summary.Condition, reason, totem.ReachabilityLatencyMs, metrics);
        }

        return new(AttemptOutcome.Observed, summary.Condition, summary.Condition == DeviceCondition.Failed ? "NetworkUnreachable" : null);
    }
}
