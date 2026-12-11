using FleetWatch.Core.Modules.Printers;
using FleetWatch.Core.Modules.Totems;
using FleetWatch.Core.Monitoring;

namespace FleetWatch.Web.Collection;

public static class CollectionHealth
{
    public static bool Ready(IReadOnlyList<CollectorRun> runs, MonitoringOptions options, DateTimeOffset now) =>
        IsCurrent(runs.FirstOrDefault(run => run.Module == PrinterModule.Id),
            options.PrinterIntervalSeconds, options.TimeoutSeconds, now) &&
        IsCurrent(runs.FirstOrDefault(run => run.Module == TotemModule.Id),
            options.TotemIntervalSeconds, options.TimeoutSeconds, now);

    public static bool IsCurrent(CollectorRun? run, int intervalSeconds, int timeoutSeconds, DateTimeOffset now) =>
        run is { Failure: null, LastCompleted: { } completed } && now >= completed &&
        now - completed < TimeSpan.FromSeconds(Math.Max(intervalSeconds, timeoutSeconds) * 3);
}
