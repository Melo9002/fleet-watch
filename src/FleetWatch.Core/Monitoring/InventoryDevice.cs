namespace FleetWatch.Core.Monitoring;

public sealed record InventoryDevice(string Id, string Module, string Category, string Name, string Address, string Location)
{
    public string SerialNumber { get; init; } = "";
    public string Room { get; init; } = "";
    public string Floor { get; init; } = "";
    public string Model { get; init; } = "";
    public string Department { get; init; } = "";
}
