using System.Text.Json;
using FleetWatch.Core.Modules.Totems;
using FleetWatch.Core.Monitoring;

namespace FleetWatch.Web.Collection.Protocols;

public sealed class TotemProtocolProbe(IReachabilityProbe reachability, IWindowsStationInspector inspector,
    ProtocolProbeSettings settings) : IMonitorProbe
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public string Module => TotemModule.Id;

    public async Task<ProbeResult> CollectAsync(InventoryDevice device, CancellationToken cancellationToken)
    {
        if (!ProbeTarget.TryParse(device.Address, out var address))
        {
            return new(AttemptOutcome.Error, DeviceCondition.Unknown, "InvalidTarget");
        }

        if (!settings.TotemProfiles.TryGetValue(device.Category, out var profile))
        {
            return new(AttemptOutcome.Error, DeviceCondition.Unknown, "StationProfileMissing");
        }

        var pingTask = reachability.CheckAsync(address, cancellationToken);
        if (!profile.RequiresInspection)
        {
            var reach = await pingTask;
            var reason = reach.Outcome == AttemptOutcome.Observed ? "ReachabilityOnlyObserved" : "NoReachabilityObservation";
            var metrics = JsonSerializer.SerializeToElement(new
            {
                reachability = reach.Status,
                session = "NotApplicable",
                application = "NotApplicable",
                printerQueue = "NotApplicable"
            }, Json);
            return new(reach.Outcome, DeviceCondition.Unknown, reason, reach.LatencyMs, metrics);
        }

        var inspectTask = inspector.InspectAsync(address, profile, cancellationToken);
        await Task.WhenAll(pingTask, inspectTask);
        var ping = await pingTask;
        var inspection = await inspectTask;
        var (condition, resultReason) = inspection.Outcome != AttemptOutcome.Observed
            ? (DeviceCondition.Unknown, inspection.Reason)
            : ResolveStation(inspection);

        return new(inspection.Outcome, condition, resultReason, ping.LatencyMs,
            JsonSerializer.SerializeToElement(new
            {
                reachability = ping.Status,
                session = inspection.Session.State.ToString(),
                sessionReason = inspection.Session.Reason,
                application = inspection.Application.State.ToString(),
                applicationReason = inspection.Application.Reason,
                printerQueue = inspection.PrinterQueue.State.ToString(),
                printerQueueReason = inspection.PrinterQueue.Reason
            }, Json));
    }

    private static (DeviceCondition Condition, string? Reason) ResolveStation(StationInspection inspection)
    {
        if (inspection.PrinterQueue.State == ComponentState.Absent)
        {
            return (DeviceCondition.Failed, inspection.PrinterQueue.Reason);
        }

        var checks = new[] { inspection.Session, inspection.Application, inspection.PrinterQueue };
        var missing = checks.FirstOrDefault(check => check.State == ComponentState.Absent);
        if (missing is not null)
        {
            return (DeviceCondition.Attention, missing.Reason);
        }

        var unknown = checks.FirstOrDefault(check => check.State == ComponentState.Unknown);
        return unknown is not null
            ? (DeviceCondition.Unknown, unknown.Reason ?? "StationInspectionPartial")
            : (DeviceCondition.Healthy, "ExpectedComponentsObserved");
    }
}
