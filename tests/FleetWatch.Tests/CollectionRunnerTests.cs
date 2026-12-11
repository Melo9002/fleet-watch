using System.Diagnostics;
using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
using FleetWatch.Web.Collection;
using FleetWatch.Web.Configuration;
using FleetWatch.Web.Demo;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit.Abstractions;

namespace FleetWatch.Tests;

public sealed class CollectionRunnerTests(ITestOutputHelper output)
{
    [Fact]
    public async Task CollectorEnforcesExplicitTargetsConcurrencyAndOutcomeRecording()
    {
        using var directory = new TemporaryDirectory();
        var settings = new FleetWatchSettings { DataDirectory = directory.Path, DemoMode = false };
        var inventory = new SqliteInventory(settings.DatabasePath);
        var devices = Enumerable.Range(10, 7).Select(index =>
            new InventoryDevice($"device-{index}", "printers", "printer", $"Fixture {index}", $"192.0.2.{index}", "A")).ToArray();
        inventory.Initialize(devices);
        var store = new MonitoringStore(settings.DatabasePath);
        store.Migrate();
        var probe = new FakeProbe();
        var options = new MonitoringOptions
        {
            EnableLiveCollection = true,
            AllowedAddresses = devices.Take(6).Select(device => device.Address).ToArray(),
            ConcurrencyPerModule = 2,
            TimeoutSeconds = 1
        };
        using var runner = new CollectionRunner(inventory, store, settings, options,
            new DemoTelemetry(DemoCatalog.Load(null, DateTimeOffset.UtcNow), store), [probe],
            TimeProvider.System, NullLogger<CollectionRunner>.Instance);

        await runner.RunOnceAsync("printers", CancellationToken.None);

        Assert.InRange(probe.Peak, 1, 2);
        Assert.Equal(6, probe.Calls);
        var run = Assert.Single(store.ReadCollectors());
        Assert.Equal(5, run.Successful);
        Assert.Equal(2, run.Unsuccessful);
        Assert.NotNull(run.FinishedAt);
        var blocked = Assert.Single(store.ReadHistory("device-16"));
        Assert.Equal("TargetNotAllowed", blocked.Result.Reason);
        var timedOut = Assert.Single(store.ReadHistory("device-10"));
        Assert.Equal(AttemptOutcome.TimedOut, timedOut.Result.Outcome);
    }

    [Fact]
    public void LiveModeWithoutExactAddressesFailsBeforeScheduling()
    {
        var config = new ConfigurationManager();
        config["FleetWatch:Monitoring:EnableLiveCollection"] = "true";
        Assert.Throws<InvalidOperationException>(() => MonitoringOptions.Read(config));
        config["FleetWatch:Monitoring:AllowedAddresses:0"] = "192.0.2.0/24";
        Assert.Throws<InvalidOperationException>(() => MonitoringOptions.Read(config));
        config["FleetWatch:Monitoring:AllowedAddresses:0"] = "192.0.2.10";
        Assert.Equal("192.0.2.10", Assert.Single(MonitoringOptions.Read(config).AllowedAddresses));
    }

    [Fact]
    public void ReadinessUsesEachModulesIntervalAndRequiresACompletedRun()
    {
        var now = DateTimeOffset.UtcNow;
        var settings = new MonitoringOptions { PrinterIntervalSeconds = 10, TotemIntervalSeconds = 3600, TimeoutSeconds = 5 };
        var printer = new CollectorRun("printers", now, null, null, null, null, false);
        var totem = new CollectorRun("totems", now, now, 1, 0, null, false, now);
        Assert.False(CollectionHealth.Ready([printer, totem], settings, now));
        Assert.False(CollectionHealth.Ready([printer with { LastCompleted = now.AddMinutes(-1) }, totem], settings, now));
        Assert.True(CollectionHealth.Ready([printer with { LastCompleted = now.AddSeconds(-10) }, totem], settings, now));
    }

    [Fact]
    public void MeasureSnapshotReadForFiveHundredSyntheticDevices()
    {
        using var directory = new TemporaryDirectory();
        var store = new MonitoringStore(directory.FilePath("performance.db"));
        store.Migrate();
        var ids = Enumerable.Range(0, 500).Select(id => $"fixture-{id}").ToArray();
        var anchor = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        foreach (var id in ids)
        {
            store.Record(id, anchor, new(AttemptOutcome.Observed, DeviceCondition.Healthy));
        }
        var memory = GC.GetTotalAllocatedBytes(precise: true);
        var timer = Stopwatch.StartNew();
        var snapshots = store.ReadSnapshots(ids);
        timer.Stop();
        output.WriteLine($"500 devices, 1,000 indexed lookups: {timer.Elapsed.TotalMilliseconds:F1} ms, " +
            $"{(GC.GetTotalAllocatedBytes(precise: true) - memory) / 1024.0:F1} KiB process allocations.");
        Assert.Equal(500, snapshots.Count);
        Assert.All(snapshots.Values, snapshot => Assert.Equal(anchor, snapshot.LastObservation?.At));
    }

    private sealed class FakeProbe : IMonitorProbe
    {
        private int active;
        private int calls;
        private int peak;
        public string Module => "printers";
        public int Calls => calls;
        public int Peak => peak;

        public async Task<ProbeResult> CollectAsync(InventoryDevice device, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref calls);
            var parallel = Interlocked.Increment(ref active);
            int current;
            while (parallel > (current = Volatile.Read(ref peak)) &&
                Interlocked.CompareExchange(ref peak, parallel, current) != current)
            {
            }
            try
            {
                await Task.Delay(device.Id == "device-10" ? TimeSpan.FromSeconds(30) : TimeSpan.FromMilliseconds(30), cancellationToken);
                return new(AttemptOutcome.Observed, DeviceCondition.Healthy);
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        }
    }
}
