using System.Text.Json;
using System.Text.Json.Serialization;
using FleetWatch.Core.Modules.Printers;
using FleetWatch.Core.Modules.Totems;
using FleetWatch.Core.Monitoring;

namespace FleetWatch.Web.Demo;

public sealed record DemoFixture(InventoryDevice Device, int? SuccessfulAgeSeconds, int? FailedAgeSeconds,
    DeviceCondition Condition, AttemptOutcome Failure, int? LatencyMs, int? BlackPercent,
    ComponentState Session, ComponentState Application, ComponentState PrinterQueue);

public sealed record DeviceSummary(InventoryDevice Device, DeviceCondition Condition,
    ObservationFreshness Freshness, CollectionAttempt? LastAttempt, DateTimeOffset? LastSuccess,
    PrinterObservation? Printer, TotemObservation? Totem);

public sealed class DemoCatalog
{
    private readonly Dictionary<string, DemoFixture> fixtures;
    private readonly DateTimeOffset anchor;

    private DemoCatalog(IEnumerable<DemoFixture> fixtures, DateTimeOffset anchor)
    {
        this.fixtures = fixtures.ToDictionary(fixture => fixture.Device.Id, StringComparer.Ordinal);
        this.anchor = anchor;
    }

    public static DemoCatalog Load(string? path, DateTimeOffset anchor)
    {
        if (path is null)
        {
            return new([], anchor);
        }

        using var input = File.OpenRead(path);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
        };
        var fixtures = JsonSerializer.Deserialize<DemoFixture[]>(input, options)
            ?? throw new InvalidDataException("The synthetic inventory is empty.");
        return new(fixtures, anchor);
    }

    public IEnumerable<InventoryDevice> Inventory => fixtures.Values.Select(fixture => fixture.Device);

    public DeviceSummary Summarize(InventoryDevice device, DateTimeOffset now, TimeSpan threshold)
    {
        if (!fixtures.TryGetValue(device.Id, out var fixture))
        {
            return new(device, DeviceCondition.Unknown, ObservationFreshness.Unknown, null, null, null, null);
        }

        if (device.Module == PrinterModule.Id)
        {
            var state = CreateState(fixture, new PrinterObservation(fixture.LatencyMs,
                [new SupplyReading("Black", fixture.BlackPercent)]));
            return new(device, state.LastSuccess?.Condition ?? DeviceCondition.Unknown, state.FreshnessAt(now, threshold),
                state.LastAttempt, state.LastSuccess?.At, state.LastSuccess?.Value, null);
        }

        var totem = CreateState(fixture, new TotemObservation(fixture.LatencyMs, fixture.Session,
            fixture.Application, fixture.PrinterQueue));
        return new(device, totem.LastSuccess?.Condition ?? DeviceCondition.Unknown, totem.FreshnessAt(now, threshold),
            totem.LastAttempt, totem.LastSuccess?.At, null, totem.LastSuccess?.Value);
    }

    private CollectionState<T> CreateState<T>(DemoFixture fixture, T reading) where T : notnull
    {
        var state = CollectionState<T>.Empty;
        if (fixture.SuccessfulAgeSeconds is int successfulAge)
        {
            state = state.RecordObservation(anchor.AddSeconds(-successfulAge), fixture.Condition, reading);
        }

        if (fixture.FailedAgeSeconds is int failedAge)
        {
            state = state.RecordFailure(anchor.AddSeconds(-failedAge), fixture.Failure);
        }

        return state;
    }
}
