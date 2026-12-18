using System.Globalization;
using System.Text;
using FleetWatch.Core.Modules.Printers;
using FleetWatch.Core.Modules.Totems;
using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
using FleetWatch.Web.Collection.Protocols;
using FleetWatch.Web.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Localization;

namespace FleetWatch.Web.Pages;

public sealed record DashboardDevice(InventoryDevice Device, DeviceSnapshot Snapshot, ObservationFreshness Freshness)
{
    public DeviceCondition Condition => Snapshot.LastObservation?.Result.Condition ?? DeviceCondition.Unknown;
    public string? Reason => Snapshot.LastObservation?.Result.Reason;
}

public sealed class IndexModel(SqliteInventory inventory, MonitoringStore store, FleetWatchSettings settings, ProtocolProbeSettings protocols,
    TimeProvider clock, IStringLocalizer<UiText> text) : PageModel
{
    public static IReadOnlyList<(string Key, string Label)> PrinterColumns { get; } =
        [("ip", "PrinterIp"), ("serial", "SerialNumber"), ("room", "RoomArea"), ("floor", "Floor"),
         ("model", "PrinterModel"), ("department", "Department")];
    [BindProperty(SupportsGet = true)] public string? Query { get; set; }
    [BindProperty(SupportsGet = true)] public string? Module { get; set; }
    [BindProperty(SupportsGet = true)] public string? State { get; set; }
    [BindProperty(SupportsGet = true)] public string? Sort { get; set; }
    [BindProperty(SupportsGet = true)] public bool Descending { get; set; }
    [BindProperty(SupportsGet = true)] public bool Compact { get; set; }
    [BindProperty(SupportsGet = true)] public bool Details { get; set; }
    [BindProperty(SupportsGet = true)] public bool Color { get; set; }
    public bool DemoMode => settings.DemoMode;
    public bool ShowDetails => Details && !Compact;
    public bool ShowColor => Color || Sort is "Cyan" or "Magenta" or "Yellow";
    public int Critical { get; private set; }
    public int NeedsAttention { get; private set; }
    public int Healthy { get; private set; }
    public int StaleOrUnknown { get; private set; }
    public int TotalDevices { get; private set; }
    public DateTimeOffset? LastCheck { get; private set; }
    public IReadOnlySet<string> ReplacementWarnings { get; private set; } = new HashSet<string>();
    public IReadOnlyList<DashboardDevice> Devices { get; private set; } = [];

    public string SupplyTone(int level) => level <= protocols.SupplyCriticalPercent ? "critical" :
        level <= protocols.SupplyWarningPercent ? "attention" : "healthy";

    public void OnGet() => Load();

    public PartialViewResult OnGetPanel()
    {
        Load();
        Response.Headers.CacheControl = "no-store";
        return Partial("_Overview", this);
    }

    public PartialViewResult OnGetReplacementLog()
    {
        var devices = inventory.ReadAll().ToDictionary(device => device.Id, StringComparer.Ordinal);
        var entries = store.ReadReplacementLog().Select(entry => (Entry: entry, Device: devices.GetValueOrDefault(entry.DeviceId))).ToArray();
        return Partial("_ReplacementLog", entries);
    }

    public string SortUrl(string column) => QueryHelpers.AddQueryString("/", new Dictionary<string, string?>
    {
        ["Query"] = Query,
        ["Module"] = Module,
        ["State"] = State,
        ["Sort"] = column,
        ["Descending"] = Sort == column && !Descending ? "true" : null,
        ["Details"] = ShowDetails ? "true" : null,
        ["Color"] = ShowColor ? "true" : null,
        ["culture"] = CultureInfo.CurrentUICulture.Name
    });

    public IActionResult OnGetExport()
    {
        Load();
        var output = new StringBuilder();
        output.AppendLine(QuoteRow([
            text["Device"], text["Category"], text["Address"], text["SerialNumber"], text["RoomArea"],
            text["Floor"], text["PrinterModel"], text["Department"], text["Location"], text["Health"],
            text["Freshness"], text["Attempt"], text["Success"], text["Supply_Black"], text["Supply_Cyan"],
            text["Supply_Magenta"], text["Supply_Yellow"], text["Supply_ImagingUnit"]
        ]));
        foreach (var row in Devices)
        {
            output.AppendLine(QuoteRow([
                row.Device.Name, DisplayText.Get(text, $"Category_{row.Device.Category}", row.Device.Category),
                row.Device.Address, row.Device.SerialNumber, RoomLabel(row.Device), row.Device.Floor,
                ModelLabel(row.Device), row.Device.Department, row.Device.Location, text[$"Device_{row.Condition}"], text[$"Freshness_{row.Freshness}"],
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
            new DashboardDevice(device, snapshots[device.Id], snapshots[device.Id].Freshness(now, maxAge)))
            .Where(row => string.IsNullOrEmpty(Module) || row.Device.Module == Module).ToArray();
        var current = rows.Where(row => row.Freshness == ObservationFreshness.Current &&
            row.Snapshot.LastAttempt?.Result.Outcome == AttemptOutcome.Observed).ToArray();
        Critical = current.Count(row => row.Condition == DeviceCondition.Failed);
        NeedsAttention = current.Count(row => row.Condition == DeviceCondition.Attention);
        Healthy = current.Count(row => row.Condition == DeviceCondition.Healthy);
        StaleOrUnknown = rows.Length - Critical - NeedsAttention - Healthy;
        TotalDevices = rows.Length;
        LastCheck = rows.Select(row => row.Snapshot.LastAttempt?.At).Max();
        ReplacementWarnings = store.ReadSuspectedReplacementDevices(now.AddDays(-7));

        var query = Query?.Trim() ?? "";
        query = query[..Math.Min(100, query.Length)];
        var filtered = rows.Where(row =>
            MatchesState(row) &&
            (query.Length == 0 || new[] { row.Device.Name, row.Device.Address, row.Device.Location,
                row.Device.Category, row.Device.Id, row.Device.SerialNumber, row.Device.Room, row.Device.Floor,
                row.Device.Model, row.Device.Department }.Any(field => field.Contains(query, StringComparison.CurrentCultureIgnoreCase))));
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

        if (Sort is "location" or "name" or "ip" or "serial" or "room" or "floor" or "model" or "department")
        {
            string Value(DashboardDevice row) => Sort switch
            {
                "location" => row.Device.Location,
                "ip" => System.Net.IPAddress.TryParse(row.Device.Address, out var ip) ? Convert.ToHexString(ip.GetAddressBytes()) : "",
                "serial" => row.Device.SerialNumber,
                "room" => RoomLabel(row.Device),
                "floor" => row.Device.Floor,
                "model" => ModelLabel(row.Device),
                "department" => row.Device.Department,
                _ => row.Device.Name
            };
            var known = rows.OrderBy(row => Value(row).Length == 0);
            return (Descending ? known.ThenByDescending(Value, StringComparer.CurrentCultureIgnoreCase) :
                known.ThenBy(Value, StringComparer.CurrentCultureIgnoreCase)).ThenBy(row => row.Device.Id, StringComparer.Ordinal);
        }

        return (Descending ? rows.OrderByDescending(Priority) : rows.OrderBy(Priority))
            .ThenBy(row => row.Device.Name, StringComparer.CurrentCultureIgnoreCase);
    }

    public static string RoomLabel(InventoryDevice device) => device.Room.Length == 0 ? device.Location : device.Room;
    public static string ModelLabel(InventoryDevice device) => device.Model.Length == 0 ? device.Name : device.Model;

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
