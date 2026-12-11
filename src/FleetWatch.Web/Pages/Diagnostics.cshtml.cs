using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
using FleetWatch.Web.Collection;
using FleetWatch.Web.Configuration;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FleetWatch.Web.Pages;

public sealed class DiagnosticsModel(MonitoringStore store, FleetWatchSettings settings,
    MonitoringOptions options, TimeProvider clock) : PageModel
{
    public bool DemoMode => settings.DemoMode;
    public bool MonitoringEnabled => settings.DemoMode || options.EnableLiveCollection;
    public MonitoringOptions Options => options;
    public IReadOnlyList<CollectorRun> Runs { get; private set; } = [];

    public void OnGet() => Runs = store.ReadCollectors();

    public string Status(CollectorRun? run, int interval)
    {
        if (!MonitoringEnabled) { return "CollectionDisabled"; }
        if (run is null) { return "CollectorIdle"; }
        var now = clock.GetUtcNow();
        if (run.Failure is not null ||
            (!CollectionHealth.IsCurrent(run, interval, options.TimeoutSeconds, now) &&
             now - run.StartedAt >= TimeSpan.FromSeconds(Math.Max(interval, options.TimeoutSeconds) * 3)))
        {
            return "CollectorUnavailable";
        }

        return run.FinishedAt.HasValue ? "CollectorAvailable" : "CollectorRunning";
    }
}
