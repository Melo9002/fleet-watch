using System.Net;
using FleetWatch.Core.Modules.Totems;
using FleetWatch.Core.Monitoring;
using FleetWatch.Web.Collection.Protocols;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FleetWatch.Tests;

public sealed class ProtocolProbeTests
{
    private static readonly InventoryDevice Printer = new("printer-test", "printers", "printer", "Printer",
        "192.0.2.40", "A");
    private static readonly InventoryDevice Totem = new("totem-test", "totems", "totem", "Totem", "192.0.2.41", "A");

    [Theory]
    [InlineData("192.0.2.45", true)]
    [InlineData("2001:db8::45", true)]
    [InlineData("192.0.2.45/24", false)]
    [InlineData("192.0.2.045", false)]
    [InlineData("192.0.2.255", false)]
    [InlineData("255.255.255.255", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("239.1.0.1", false)]
    [InlineData("192.0.2.45:161", false)]
    [InlineData("clock.invalid", false)]
    [InlineData("ff02::1%4", false)]
    public void TargetIsLimitedToExplicitUnicastIpAddresses(string value, bool expected)
    {
        Assert.Equal(expected, ProbeTarget.TryParse(value, out _));
    }

    [Fact]
    public async Task UnsafeAddressNeverReachesEitherNetworkAdapter()
    {
        var ping = new PingStub(new("Reachable", 1, AttemptOutcome.Observed));
        var mib = new MibStub(new(AttemptOutcome.Observed, null, []));
        var probe = new PrinterProtocolProbe(ping, mib, new());

        var result = await probe.CollectAsync(Printer with { Address = "192.0.2.40/24" }, CancellationToken.None);

        Assert.Equal("InvalidTarget", result.Reason);
        Assert.Equal(0, ping.Count);
        Assert.Equal(0, mib.Count);
    }

    [Fact]
    public void SuppliesUseMibTypesColorsAndLevelsWithoutInventingMeasurements()
    {
        var supplies = PrinterProtocolProbe.Normalize([
            new("1.2", 21, 3, "black", null, 19, 100, 0),
            new("1.3", 3, 3, "cyan", null, 18, 4000, 1000),
            new("1.4", 3, 3, null, "Toner Magenta", 19, 100, -3),
            new("1.5", 9, 3, null, "Drum", 19, 100, 98),
            new("1.6", 4, 4, "yellow", "Waste toner", 19, 100, 12),
            new("2.2", 21, 3, "black", null, 19, 100, 40)
        ]).ToDictionary(supply => supply.Key);

        Assert.Equal(0, supplies["Black"].Percent);
        Assert.Equal("1.2", supplies["Black"].InstanceId);
        Assert.Equal(25, supplies["Cyan"].Percent);
        Assert.Equal("Unknown", supplies["Magenta"].State);
        Assert.Null(supplies["Magenta"].Percent);
        Assert.Equal("Unsupported", supplies["Yellow"].State);
        Assert.Equal(98, supplies["ImagingUnit"].Percent);
    }

    [Fact]
    public async Task SnmpDataCanBeObservedWhenIcmpIsBlocked()
    {
        var probe = new PrinterProtocolProbe(new PingStub(new("NoReply", null, AttemptOutcome.TimedOut)),
            new MibStub(new(AttemptOutcome.Observed, null, [
                new("1.9", 21, 3, "black", null, 19, 100, 3)
            ], 12345)), new());

        var result = await probe.CollectAsync(Printer, CancellationToken.None);

        Assert.Equal(AttemptOutcome.Observed, result.Outcome);
        Assert.Equal(DeviceCondition.Failed, result.Condition);
        Assert.Equal("SupplyCritical", result.Reason);
        Assert.Equal(12345u, result.Metrics!.Value.GetProperty("uptimeTicks").GetUInt32());
        Assert.Equal("NoReply", result.Metrics.Value.GetProperty("reachability").GetString());
        Assert.Null(result.LatencyMs);
    }

    [Fact]
    public async Task IcmpSuccessDoesNotConvertSnmpFailureIntoHealthySupplies()
    {
        var probe = new PrinterProtocolProbe(new PingStub(new("Reachable", 4, AttemptOutcome.Observed)),
            new MibStub(new(AttemptOutcome.AccessDenied, "SnmpAccessDenied", [])), new());

        var result = await probe.CollectAsync(Printer, CancellationToken.None);

        Assert.Equal(4, result.LatencyMs);
        Assert.Equal(AttemptOutcome.AccessDenied, result.Outcome);
        Assert.Equal(DeviceCondition.Unknown, result.Condition);
        Assert.False(result.Metrics!.Value.TryGetProperty("supplies", out _));
    }

    [Fact]
    public async Task ClockUsesOnlyReachabilityAndMakesNoStationClaim()
    {
        var inspector = new InspectorStub(new(AttemptOutcome.Error, "WmiQueryError",
            new(ComponentState.Unknown), new(ComponentState.Unknown), new(ComponentState.Unknown)));
        var probe = new TotemProtocolProbe(new PingStub(new("Reachable", 7, AttemptOutcome.Observed)), inspector, new());

        var result = await probe.CollectAsync(Totem with { Category = "clock" }, CancellationToken.None);

        Assert.Equal(0, inspector.Count);
        Assert.Equal(AttemptOutcome.Observed, result.Outcome);
        Assert.Equal(DeviceCondition.Unknown, result.Condition);
        Assert.Equal("ReachabilityOnlyObserved", result.Reason);
        Assert.Equal("NotApplicable", result.Metrics!.Value.GetProperty("printerQueue").GetString());
    }

    [Theory]
    [InlineData(AttemptOutcome.AccessDenied, ComponentState.Unknown, "WmiAccessDenied", DeviceCondition.Unknown)]
    [InlineData(AttemptOutcome.Observed, ComponentState.Absent, "PrinterQueueReportedOffline", DeviceCondition.Failed)]
    [InlineData(AttemptOutcome.Observed, ComponentState.Unknown, "PrinterQueueStatusUnknown", DeviceCondition.Unknown)]
    [InlineData(AttemptOutcome.Observed, ComponentState.Present, "ExpectedComponentsObserved", DeviceCondition.Healthy)]
    public async Task TotemKeepsQueueProblemsDistinctFromInspectionFailures(AttemptOutcome outcome, ComponentState queue,
        string reason, DeviceCondition expected)
    {
        var inspector = new InspectorStub(new(outcome, outcome == AttemptOutcome.Observed ? null : reason,
            new(ComponentState.Present), new(ComponentState.Present),
            new(queue, queue == ComponentState.Present ? null : reason)));
        var probe = new TotemProtocolProbe(new PingStub(new("Reachable", 7, AttemptOutcome.Observed)), inspector, new());

        var result = await probe.CollectAsync(Totem, CancellationToken.None);

        Assert.Equal(outcome, result.Outcome);
        Assert.Equal(expected, result.Condition);
        Assert.Equal(reason, result.Reason);
        Assert.Equal(queue.ToString(), result.Metrics!.Value.GetProperty("printerQueue").GetString());
    }

    [Fact]
    public void ExplicitProfileReplacesDefaultProcessList()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Protocols:TotemProfiles:totem:ExpectedProcesses:0"] = "synthetic.exe",
            ["Protocols:TotemProfiles:totem:ExpectedPrinterQueue"] = "Example Queue"
        }).Build();
        using var services = new ServiceCollection().AddFleetWatchProtocolProbes(config.GetSection("Protocols"))
            .BuildServiceProvider();
        var settings = services.GetRequiredService<ProtocolProbeSettings>();

        Assert.Equal("synthetic.exe", Assert.Single(settings.TotemProfiles["totem"].ExpectedProcesses));
        Assert.Equal("Example Queue", settings.TotemProfiles["totem"].ExpectedPrinterQueue);
        Assert.False(settings.TotemProfiles["clock"].RequiresInspection);
        Assert.Collection(services.GetServices<IMonitorProbe>(),
            probe => Assert.Equal("printers", probe.Module), probe => Assert.Equal("totems", probe.Module));
    }

    private sealed class PingStub(ReachabilityReading result) : IReachabilityProbe
    {
        public int Count { get; private set; }

        public Task<ReachabilityReading> CheckAsync(IPAddress address, CancellationToken cancellationToken)
        {
            Count++;
            return Task.FromResult(result);
        }
    }

    private sealed class MibStub(PrinterMibResult result) : IPrinterMibReader
    {
        public int Count { get; private set; }

        public Task<PrinterMibResult> ReadAsync(IPAddress address, CancellationToken cancellationToken)
        {
            Count++;
            return Task.FromResult(result);
        }
    }

    private sealed class InspectorStub(StationInspection result) : IWindowsStationInspector
    {
        public int Count { get; private set; }

        public Task<StationInspection> InspectAsync(IPAddress address, TotemCheckProfile profile,
            CancellationToken cancellationToken)
        {
            Count++;
            return Task.FromResult(result);
        }
    }
}
