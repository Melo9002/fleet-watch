using FleetWatch.Core.Modules.Printers;
using FleetWatch.Core.Modules.Totems;
using FleetWatch.Core.Monitoring;
using FleetWatch.Web.Collection.Protocols;

namespace FleetWatch.Web.Inventory;

public sealed class InventoryDraft
{
    public string? Id { get; set; }
    public string? Module { get; set; }
    public string? Category { get; set; }
    public string? Name { get; set; }
    public string? Address { get; set; }
    public string? Location { get; set; }
    public string? SerialNumber { get; set; }
    public string? Room { get; set; }
    public string? Floor { get; set; }
    public string? Model { get; set; }
    public string? Department { get; set; }

    public static InventoryDraft FromDevice(InventoryDevice device) => new()
    {
        Id = device.Id,
        Module = device.Module,
        Category = device.Category,
        Name = device.Name,
        Address = device.Address,
        Location = device.Location,
        SerialNumber = device.SerialNumber,
        Room = device.Room,
        Floor = device.Floor,
        Model = device.Model,
        Department = device.Department
    };
}

public static class InventoryValidation
{
    public static string? Validate(InventoryDraft draft, out InventoryDevice? device)
    {
        device = null;
        var id = draft.Id?.Trim().ToLowerInvariant();
        if (!string.IsNullOrEmpty(id) && !Slug(id, 64))
        {
            return "InvalidId";
        }

        var module = draft.Module?.Trim().ToLowerInvariant();
        if (module is not (PrinterModule.Id or TotemModule.Id))
        {
            return "InvalidModule";
        }

        var category = draft.Category?.Trim().ToLowerInvariant() ?? "";
        if (!Slug(category, 32) || (module == PrinterModule.Id && category != PrinterModule.Category))
        {
            return "InvalidCategory";
        }

        var name = draft.Name?.Trim() ?? "";
        var location = draft.Location?.Trim() ?? "";
        if (name.Length is < 1 or > 100 || name.Any(char.IsControl))
        {
            return "InvalidName";
        }

        if (location.Length > 100 || location.Any(char.IsControl))
        {
            return "InvalidLocation";
        }

        var target = draft.Address?.Trim() ?? "";
        if (ProbeTarget.TryParse(target, out var address))
        {
            target = address.ToString();
        }
        else if (target.Length != 0 || module != PrinterModule.Id)
        {
            return "InvalidAddress";
        }

        string[] identification = [draft.SerialNumber?.Trim() ?? "", draft.Room?.Trim() ?? "", draft.Floor?.Trim() ?? "",
            draft.Model?.Trim() ?? "", draft.Department?.Trim() ?? ""];
        if (identification.Any(value => value.Length > 100 || value.Any(char.IsControl)))
        {
            return "InvalidIdentification";
        }

        device = new(string.IsNullOrEmpty(id) ? Guid.NewGuid().ToString("N") : id, module, category, name, target, location)
        {
            SerialNumber = identification[0],
            Room = identification[1],
            Floor = identification[2],
            Model = identification[3],
            Department = identification[4]
        };
        return null;
    }

    private static bool Slug(string value, int maximumLength) =>
        value.Length >= 1 && value.Length <= maximumLength &&
        char.IsAsciiLetterOrDigit(value[0]) && char.IsAsciiLetterOrDigit(value[^1]) &&
        value.All(character => char.IsAsciiLetterOrDigit(character) || character == '-');

}
