using FleetWatch.Core.Modules.Printers;
using FleetWatch.Core.Modules.Totems;
using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
using FleetWatch.Web.Configuration;
using FleetWatch.Web.Maintenance;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace FleetWatch.Tests;

public sealed class MaintenanceTests
{
    private static readonly InventoryDevice Station = new("test-station", TotemModule.Id,
        TotemModule.Totem, "Test Station", "192.0.2.40", "A");
    private static readonly InventoryDevice ClockStation = new("test-clock", TotemModule.Id,
        TotemModule.Clock, "Test Clock", "192.0.2.41", "A");
    private static readonly InventoryDevice Printer = new("test-printer", PrinterModule.Id,
        PrinterModule.Category, "Test Printer", "192.0.2.42", "A");

    [Fact]
    public async Task DefaultRejectsOperationsAndTouchesNoTransport()
    {
        using var scenario = new Scenario(new());
        Assert.Null(scenario.Service.Mode);
        Assert.Null(scenario.Service.Preview(Station.Id, "tester"));
        Assert.Equal(RestartResult.Disabled, await scenario.Service.RequestAsync("anything", Station.Name, "tester"));
        Assert.Empty(scenario.ReadOperations());
        Assert.Empty(scenario.Transport.Calls);
    }

    [Fact]
    public async Task AuthorizedSyntheticRestartPersistsEveryTransitionAndRejectsReplay()
    {
        using var scenario = new Scenario(new() { EnableSyntheticRestart = true });
        var preview = Assert.IsType<RestartPreview>(scenario.Service.Preview(Station.Id, "tester"));
        Assert.Equal(Station, Assert.Single(scenario.Service.Targets));
        Assert.Equal(RestartResult.Accepted, await scenario.Service.RequestAsync(preview.Token, Station.Name, "tester"));
        Assert.Equal(RestartResult.CooldownOrDuplicate,
            await scenario.Service.RequestAsync(preview.Token, Station.Name, "tester"));
        Assert.Single(scenario.Transport.Calls);
        var operation = Assert.Single(scenario.ReadOperations());
        Assert.Equal(RestartStatus.Verified, operation.Status);
        Assert.Equal("tester", operation.Actor);
        Assert.Equal(Station.Id, operation.DeviceId);
        Assert.Equal(new[] { RestartStatus.Requested, RestartStatus.Executed, RestartStatus.Verified },
            scenario.ReadEvents(operation.Id).Select(entry => entry.Status));
    }

    [Fact]
    public async Task WrongActorWrongNameTamperingAndExpiredConfirmationNeverDispatch()
    {
        using var scenario = new Scenario(new() { EnableSyntheticRestart = true });
        var preview = Assert.IsType<RestartPreview>(scenario.Service.Preview(Station.Id, "tester"));
        Assert.Null(scenario.Service.Preview(ClockStation.Id, "tester"));
        Assert.Null(scenario.Service.Preview(Printer.Id, "tester"));
        Assert.Equal(RestartResult.InvalidConfirmation, await scenario.Service.RequestAsync(preview.Token, Station.Name, "other"));
        Assert.Equal(RestartResult.InvalidConfirmation, await scenario.Service.RequestAsync(preview.Token, "another station", "tester"));
        Assert.Equal(RestartResult.InvalidConfirmation, await scenario.Service.RequestAsync("tampered-" + preview.Token, Station.Name, "tester"));
        scenario.Clock.Now += TimeSpan.FromMinutes(5);
        Assert.Equal(RestartResult.InvalidConfirmation, await scenario.Service.RequestAsync(preview.Token, Station.Name, "tester"));
        Assert.Empty(scenario.Transport.Calls);
        Assert.Empty(scenario.ReadOperations());
    }

    [Theory]
    [InlineData(RestartStatus.Executed)]
    [InlineData(RestartStatus.Failed)]
    [InlineData(RestartStatus.OutcomeUnknown)]
    public async Task OutcomeIsRecordedWithoutFalseVerification(RestartStatus outcome)
    {
        using var scenario = new Scenario(new() { EnableSyntheticRestart = true });
        scenario.Transport.Status = outcome;
        scenario.Transport.Verified = false;
        var preview = Assert.IsType<RestartPreview>(scenario.Service.Preview(Station.Id, "tester"));
        Assert.Equal(RestartResult.Accepted, await scenario.Service.RequestAsync(preview.Token, Station.Name, "tester"));
        Assert.Equal(outcome, Assert.Single(scenario.ReadOperations()).Status);
        scenario.Clock.Now += TimeSpan.FromMinutes(3);
        var another = Assert.IsType<RestartPreview>(scenario.Service.Preview(Station.Id, "tester"));
        if (outcome == RestartStatus.OutcomeUnknown)
        {
            Assert.Equal(RestartResult.CooldownOrDuplicate,
                await scenario.Service.RequestAsync(another.Token, Station.Name, "tester"));
            Assert.Single(scenario.Transport.Calls);
        }
    }

    [Fact]
    public async Task WindowsModeRequiresExactAllowlistAndCannotUseSyntheticFlag()
    {
        using var disabled = new Scenario(new() { EnableSyntheticRestart = true }, demoMode: false);
        Assert.Null(disabled.Service.Mode);
        using var enabled = new Scenario(new()
        {
            EnableLiveWindowsRestart = true,
            LiveTargets = new()
            {
                [Station.Id] = Station.Address,
                [ClockStation.Id] = ClockStation.Address
            }
        }, demoMode: false);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Null(enabled.Service.Mode);
            Assert.Empty(enabled.Service.Targets);
            return;
        }

        Assert.Equal(RestartMode.Windows, enabled.Service.Mode);
        var preview = Assert.IsType<RestartPreview>(enabled.Service.Preview(Station.Id, "tester"));
        Assert.Equal(Station, Assert.Single(enabled.Service.Targets));
        Assert.Equal(RestartResult.Accepted, await enabled.Service.RequestAsync(preview.Token, Station.Name, "tester"));
        Assert.Equal(RestartMode.Windows, Assert.Single(enabled.Transport.Calls));
        Assert.Equal(RestartStatus.Executed, Assert.Single(enabled.ReadOperations()).Status);
    }

    [Theory]
    [InlineData("192.0.2.40", true)]
    [InlineData("test-station", false)]
    [InlineData("192.0.2.40;bad", false)]
    [InlineData("192.0.2.004", false)]
    [InlineData("192.0.2.255", false)]
    [InlineData("224.0.0.1", false)]
    [InlineData("127.0.0.1", false)]
    [InlineData("2001:db8::1", false)]
    public void WindowsTargetsMustBeCanonicalEligibleIPv4(string address, bool expected) =>
        Assert.Equal(expected, StationRestartTransport.IsAllowedAddress(address));

    [Fact]
    public async Task SyntheticTransportVerifiesAnExactObservedRestartOnly()
    {
        var transport = new StationRestartTransport();
        var requestId = Guid.NewGuid();
        Assert.False(await transport.VerifyAsync(RestartMode.Synthetic, Station, requestId, CancellationToken.None));
        Assert.Equal(RestartStatus.Executed,
            await transport.ExecuteAsync(RestartMode.Synthetic, Station, requestId, CancellationToken.None));
        Assert.False(await transport.VerifyAsync(RestartMode.Synthetic, Station, Guid.NewGuid(), CancellationToken.None));
        Assert.True(await transport.VerifyAsync(RestartMode.Synthetic, Station, requestId, CancellationToken.None));
    }

    private sealed class Scenario : IDisposable
    {
        private readonly TemporaryDirectory directory = new();
        private readonly string database;

        public AdjustableClock Clock { get; } = new();
        public RecordingTransport Transport { get; } = new();
        public MaintenanceService Service { get; }

        public Scenario(MaintenanceSettings settings, bool demoMode = true)
        {
            var config = new FleetWatchSettings { DemoMode = demoMode, DataDirectory = directory.Path };
            database = config.DatabasePath;
            var inventory = new SqliteInventory(database);
            inventory.Initialize([Station, ClockStation, Printer]);
            Service = new(config, settings, inventory, new(database), Transport, new EphemeralDataProtectionProvider(),
                Clock, new RunningHost(), NullLogger<MaintenanceService>.Instance);
        }

        public IReadOnlyList<RestartOperation> ReadOperations() => new RestartAudit(database).ReadRecent();
        public IReadOnlyList<RestartAuditEvent> ReadEvents(Guid id) => new RestartAudit(database).ReadEvents(id);
        public void Dispose() => directory.Dispose();

    }

    private sealed class AdjustableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class RunningHost : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

    private sealed class RecordingTransport : IRestartTransport
    {
        public List<RestartMode> Calls { get; } = [];
        public RestartStatus Status { get; set; } = RestartStatus.Executed;
        public bool Verified { get; set; } = true;

        public Task<RestartStatus> ExecuteAsync(RestartMode mode, InventoryDevice target, Guid requestId,
            CancellationToken cancellationToken)
        {
            Calls.Add(mode);
            return Task.FromResult(Status);
        }

        public bool CanVerify(RestartMode mode) => mode == RestartMode.Synthetic;

        public Task<bool> VerifyAsync(RestartMode mode, InventoryDevice target, Guid requestId,
            CancellationToken cancellationToken) => Task.FromResult(Verified);
    }
}
