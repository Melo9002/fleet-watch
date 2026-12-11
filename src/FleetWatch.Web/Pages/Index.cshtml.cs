using System.Globalization;
using System.Text;
using FleetWatch.Core.Modules.Printers;
using FleetWatch.Core.Modules.Totems;
using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
using FleetWatch.Web.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Localization;

namespace FleetWatch.Web.Pages;

public sealed record DashboardDevice(InventoryDevice Device, DeviceSnapshot Snapshot, ObservationFreshness Freshness)
{
    public DeviceCondition Condition => Snapshot.LastObservation?.Result.Condition ?? DeviceCondition.Unknown;
    public string? Reason => Snapshot.LastObservation?.Result.Reason;
}

public sealed class IndexModel(SqliteInventory inventory, MonitoringStore store, FleetWatchSettings settings,
    TimeProvider clock, IStringLocalizer<UiText> text) : PageModel
{
    [BindProperty(SupportsGet = true)] public string? Query { get; set; }
    [BindProperty(SupportsGet = true)] public string? Module { get; set; }
    [BindProperty(SupportsGet = true)] public string? State { get; set; }
    [BindProperty(SupportsGet = true)] public string? Sort { get; set; }
    [BindProperty(SupportsGet = true)] public bool Descending { get; set; }
    [BindProperty(SupportsGet = true)] public bool Compact { get; set; }
    public bool DemoMode => settings.DemoMode;
    public int NeedsAttention { get; private set; }
    public int Healthy { get; private set; }
    public int StaleOrUnknown { get; private set; }
    public int OpenAlerts { get; private set; }
    public IReadOnlyList<DashboardDevice> Devices { get; private set; } = [];

    public void OnGet() => Load();

    public PartialViewResult OnGetPanel()
    {
        Load();
        Response.Headers.CacheControl = "no-store";
        return Partial("_Overview", this);
    }

    public IActionResult OnGetExport()
    {
        Load();
        var output = new StringBuilder();
        output.AppendLine(QuoteRow([
            text["Device"], text["Category"], text["Address"], text["Location"], text["Health"],
            text["Freshness"], text["Attempt"], text["Success"], text["Supply_Black"], text["Supply_Cyan"],
            text["Supply_Magenta"], text["Supply_Yellow"], text["Supply_ImagingUnit"]
        ]));
        foreach (var row in Devices)
        {
            output.AppendLine(QuoteRow([
                row.Device.Name, DisplayText.Get(text, $"Category_{row.Device.Category}", row.Device.Category),
                row.Device.Address, row.Device.Location, text[$"Device_{row.Condition}"], text[$"Freshness_{row.Freshness}"],
                row.Snapshot.LastAttempt?.At.ToString("O", CultureInfo.InvariantCulture) ?? "",
                row.Snapshot.LastObservation?.At.ToString("O", CultureInfo.InvariantCulture) ?? "",
                ..DisplayText.Supplies.Select(key => DisplayText.Level(row.Snapshot.LastObservation?.Result.Metrics, key)
                    ?.ToString(CultureInfo.InvariantCulture) ?? "")
            ]));
        }

        return File(Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(output.ToString())).ToArray(),
            "text/csv; charset=utf-8", "fleetwatch.csv");
    }

    private static string QuoteRow(IEnumerable<string> fields) => string.Join(",", fields.Select(value =>
    {
        if (value.Length > 0 && (value[0] is '\t' or '\r' or '\n' ||
            value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' or '\uFF1D' or '\uFF0B' or '\uFF0D' or '\uFF20'))
        {
            value = "'" + value;
        }

        return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    }));

    private void Load()
    {
        var now = clock.GetUtcNow();
        var inventoryRows = inventory.ReadAll();
        var snapshots = store.ReadSnapshots(inventoryRows.Select(device => device.Id));
        var maxAge = TimeSpan.FromSeconds(settings.StaleAfterSeconds);
        var rows = inventoryRows.Select(device =>
            new DashboardDevice(device, snapshots[device.Id], snapshots[device.Id].Freshness(now, maxAge))).ToArray();
        NeedsAttention = rows.Count(row => row.Freshness == ObservationFreshness.Current &&
            row.Condition is DeviceCondition.Attention or DeviceCondition.Failed);
        Healthy = rows.Count(row => row.Freshness == ObservationFreshness.Current &&
            row.Condition == DeviceCondition.Healthy && row.Snapshot.LastAttempt?.Result.Outcome == AttemptOutcome.Observed);
        StaleOrUnknown = rows.Length - NeedsAttention - Healthy;
        OpenAlerts = store.ReadAlerts().Count(alert => alert.RecoveredAt is null && snapshots.ContainsKey(alert.DeviceId));

        var query = Query?.Trim() ?? "";
        query = query[..Math.Min(100, query.Length)];
        var filtered = rows.Where(row =>
            (string.IsNullOrEmpty(Module) || row.Device.Module == Module) &&
            MatchesState(row) &&
            (query.Length == 0 || new[] { row.Device.Name, row.Device.Address, row.Device.Location,
                row.Device.Category, row.Device.Id }.Any(field => field.Contains(query, StringComparison.CurrentCultureIgnoreCase))));
        Devices = Order(filtered).ToArray();
    }

    private bool MatchesState(DashboardDevice row) => State switch
    {
        "attention" => row.Freshness == ObservationFreshness.Current && row.Condition is DeviceCondition.Attention or DeviceCondition.Failed,
        "stale" => row.Freshness == ObservationFreshness.Stale,
        "unknown" => row.Freshness == ObservationFreshness.Unknown || row.Condition == DeviceCondition.Unknown,
        "unreachable" => DisplayText.MetricString(row.Snapshot.LastAttempt?.Result.Metrics, "reachability") is "Unreachable" or "NoReply",
        _ => true
    };

    private IOrderedEnumerable<DashboardDevice> Order(IEnumerable<DashboardDevice> rows)
    {
        if (DisplayText.Supplies.Contains(Sort, StringComparer.Ordinal))
        {
            int? Supply(DashboardDevice row) => DisplayText.Level(row.Snapshot.LastObservation?.Result.Metrics, Sort!);
            var known = rows.OrderBy(row => Supply(row) is null);
            return (Descending ? known.ThenByDescending(Supply) : known.ThenBy(Supply))
                .ThenBy(row => row.Device.Name, StringComparer.CurrentCultureIgnoreCase);
        }

        if (Sort == "location" || Sort == "name")
        {
            string Value(DashboardDevice row) => Sort == "location" ? row.Device.Location : row.Device.Name;
            return (Descending ? rows.OrderByDescending(Value, StringComparer.CurrentCultureIgnoreCase) :
                rows.OrderBy(Value, StringComparer.CurrentCultureIgnoreCase)).ThenBy(row => row.Device.Id, StringComparer.Ordinal);
        }

        return (Descending ? rows.OrderByDescending(Priority) : rows.OrderBy(Priority))
            .ThenBy(row => row.Device.Name, StringComparer.CurrentCultureIgnoreCase);
    }

    public static int Priority(DashboardDevice row) => (row.Freshness, row.Condition) switch
    {
        (ObservationFreshness.Current, DeviceCondition.Failed) => 0,
        (ObservationFreshness.Current, DeviceCondition.Attention) => 1,
        (ObservationFreshness.Unknown, _) => 2,
        (ObservationFreshness.Stale, _) => 3,
        (_, DeviceCondition.Unknown) => 4,
        _ => 5
    };
}
