using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace FleetWatch.Web.Pages;

public sealed class DeviceModel(SqliteInventory inventory, MonitoringStore store) : PageModel
{
    public InventoryDevice Device { get; private set; } = null!;
    public IReadOnlyList<StoredAttempt> History { get; private set; } = [];
    public IReadOnlyList<DeviceEvent> Events { get; private set; } = [];

    public IActionResult OnGet(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 100 ||
            inventory.ReadAll().FirstOrDefault(device => device.Id == id) is not { } device)
        {
            return NotFound();
        }

        Device = device;
        History = store.ReadHistory(id, 200);
        Events = store.ReadEvents(id);
        return Page();
    }
}
