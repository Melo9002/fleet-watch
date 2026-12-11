using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
using FleetWatch.Web.Inventory;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.Extensions.Localization;

namespace FleetWatch.Web.Pages.Inventory;

[Authorize(Policy = "Administrator")]
[RequestSizeLimit(InventoryCsv.MaximumBytes + 65536)]
[RequestFormLimits(MultipartBodyLengthLimit = InventoryCsv.MaximumBytes + 65536, ValueCountLimit = 32)]
public sealed class IndexModel(SqliteInventory store, IStringLocalizer<InventoryText> text) : PageModel
{
    public IReadOnlyList<InventoryDevice> Devices { get; private set; } = [];

    [BindProperty(SupportsGet = true)]
    public string? Query { get; set; }

    [BindProperty]
    public InventoryDraft Draft { get; set; } = new();

    [BindProperty]
    public IFormFile? Upload { get; set; }

    [TempData]
    public string? Feedback { get; set; }

    public bool Editing => !string.IsNullOrEmpty(Draft.Id);

    public void OnGet(string? edit)
    {
        LoadInventory();
        if (!string.IsNullOrWhiteSpace(edit))
        {
            var device = store.ReadAll().SingleOrDefault(device => device.Id == edit);
            if (device is null)
            {
                ModelState.AddModelError(string.Empty, text["DeviceMissing"]);
            }
            else
            {
                Draft = InventoryDraft.FromDevice(device);
            }
        }
    }

    public IActionResult OnPostSave()
    {
        var editing = Editing;
        var error = InventoryValidation.Validate(Draft, out var device);
        if (device is null)
        {
            return ShowError(error!);
        }

        if (!(editing ? store.Update(device) : store.InsertAll([device])))
        {
            return ShowError(editing ? "IdentityLocked" : "DuplicateId");
        }

        Feedback = editing ? "Saved" : "Created";
        return RedirectToPage();
    }

    public IActionResult OnPostDelete(string id, bool confirmed)
    {
        if (!confirmed)
        {
            return ShowError("ConfirmRequired");
        }

        if (string.IsNullOrWhiteSpace(id) || !store.Delete(id))
        {
            return ShowError("DeviceMissing");
        }

        Feedback = "Deleted";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnPostImportAsync(CancellationToken cancellationToken)
    {
        if (Upload is null || Upload.Length == 0)
        {
            return ShowError("CsvMissing");
        }

        if (Upload.Length > InventoryCsv.MaximumBytes)
        {
            return ShowError("CsvSize");
        }

        using var stream = Upload.OpenReadStream();
        var parsed = await InventoryCsv.ReadAsync(stream, cancellationToken);
        if (parsed.Error is { } error)
        {
            return ShowError(error, parsed.Row);
        }

        if (!store.InsertAll(parsed.Devices))
        {
            return ShowError("DuplicateId");
        }

        Feedback = "Imported";
        return RedirectToPage();
    }

    public async Task<IActionResult> OnGetExportAsync(CancellationToken cancellationToken)
    {
        Response.ContentType = "text/csv; charset=utf-8";
        Response.Headers.ContentDisposition = "attachment; filename=\"fleetwatch-inventory.csv\"";
        await InventoryCsv.WriteAsync(Response.Body, store.ReadRows(), cancellationToken);
        return new EmptyResult();
    }

    private IActionResult ShowError(string error, int? row = null)
    {
        ModelState.AddModelError(string.Empty, row.HasValue ? text["CsvRowError", row.Value, text[error].Value] : text[error]);
        LoadInventory();
        return Page();
    }

    private void LoadInventory()
    {
        var devices = store.ReadAll();
        var query = Query?.Trim();
        Devices = string.IsNullOrEmpty(query)
            ? devices
            : devices.Where(device => new[] { device.Id, device.Name, device.Address, device.Location, device.Category }
                .Any(value => value.Contains(query, StringComparison.OrdinalIgnoreCase))).ToArray();
    }
}
