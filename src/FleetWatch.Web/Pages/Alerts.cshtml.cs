using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FleetWatch.Web.Pages;

public sealed class AlertsModel(SqliteInventory inventory, MonitoringStore store) : PageModel
{
    public IReadOnlyList<OperationalAlert> Alerts { get; private set; } = [];
    public IReadOnlyList<DeviceEvent> Events { get; private set; } = [];
    public IReadOnlyDictionary<string, string> Names { get; private set; } = new Dictionary<string, string>();

    public void OnGet()
    {
        Names = inventory.ReadAll().ToDictionary(device => device.Id, device => device.Name, StringComparer.Ordinal);
        Alerts = store.ReadAlerts().Where(alert => Names.ContainsKey(alert.DeviceId)).ToArray();
        Events = store.ReadEvents();
    }
}
