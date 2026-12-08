using FleetWatch.Core.Modules.Printers;
using FleetWatch.Core.Modules.Totems;
using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
using FleetWatch.Web.Branding;
using FleetWatch.Web.Configuration;
using FleetWatch.Web.Demo;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FleetWatch.Web.Pages;

public sealed record DashboardModule(string LabelKey, IReadOnlyList<DeviceSummary> Devices);

public sealed class IndexModel(SqliteInventory inventory, DemoCatalog catalog, FleetWatchSettings settings,
    ResolvedBranding branding, TimeProvider clock) : PageModel
{
    public ResolvedBranding Branding => branding;
    public bool DemoMode => settings.DemoMode;
    public CollectorStatus Collector { get; } = new(CollectorAvailability.Unknown, null);
    public IReadOnlyList<DashboardModule> Modules { get; private set; } = [];

    public void OnGet()
    {
        var now = clock.GetUtcNow();
        var threshold = TimeSpan.FromSeconds(settings.StaleAfterSeconds);
        var devices = inventory.ReadAll();
        Modules =
        [
            new("Printers", devices.Where(device => device.Module == PrinterModule.Id)
                .Select(device => catalog.Summarize(device, now, threshold)).ToArray()),
            new("Totems", devices.Where(device => device.Module == TotemModule.Id)
                .Select(device => catalog.Summarize(device, now, threshold)).ToArray())
        ];
    }
}
