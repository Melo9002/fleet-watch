namespace FleetWatch.Core.Modules.Totems;

public static class TotemModule
{
    public const string Id = "totems";
    public const string Totem = "totem";
    public const string Panel = "panel";
    public const string Clock = "clock";
}

public enum ComponentState { Present, Absent, Unknown, NotApplicable }

public sealed record TotemObservation(int? ReachabilityLatencyMs, ComponentState Session,
    ComponentState Application, ComponentState PrinterQueue);
