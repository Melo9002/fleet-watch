using System.Text.Json;
using FleetWatch.Core.Modules.Printers;
using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
using FleetWatch.Web.Configuration;
using FleetWatch.Web.Security;

namespace FleetWatch.Tests;

public sealed class CampaignPersistenceTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void RemovedDeviceIdsCannotBeReusedAndLateProbeResultsAreIgnored()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.FilePath("inventory.db");
        var inventory = new SqliteInventory(path);
        var device = new InventoryDevice("synthetic", "printers", "printer", "Fixture", "192.0.2.50", "A");
        inventory.Initialize([device]);
        var store = new MonitoringStore(path);
        store.Migrate();
        store.Record(device.Id, Start, new(AttemptOutcome.Observed, DeviceCondition.Healthy), source: device);
        Assert.False(inventory.Update(device with { Address = "192.0.2.51" }));
        Assert.True(inventory.Delete(device.Id));
        Assert.False(inventory.InsertAll([device with { Address = "192.0.2.51" }]));
        inventory.Initialize([device]);
        Assert.Empty(inventory.ReadAll());
        store.Record(device.Id, Start.AddMinutes(1), new(AttemptOutcome.Observed, DeviceCondition.Failed), source: device);
        Assert.Equal(Start, Assert.Single(store.ReadHistory(device.Id)).At);
    }

    [Fact]
    public void MigrationAndReopenPreserveObservationsAttemptsAndRecovery()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.FilePath("telemetry.db");
        var store = new MonitoringStore(path);
        store.Migrate();
        store.Record("unit", Start, new(AttemptOutcome.Observed, DeviceCondition.Attention, "SupplyWarning", 9));
        store.Record("unit", Start.AddMinutes(2), new(AttemptOutcome.TimedOut, DeviceCondition.Healthy, "CollectionTimeout"));

        store = new(path);
        store.Migrate();
        var snapshot = store.ReadSnapshots(["unit"])["unit"];
        Assert.Equal(AttemptOutcome.TimedOut, snapshot.LastAttempt!.Result.Outcome);
        Assert.Equal(DeviceCondition.Unknown, snapshot.LastAttempt.Result.Condition);
        Assert.Equal(DeviceCondition.Attention, snapshot.LastObservation!.Result.Condition);
        Assert.Equal(ObservationFreshness.Stale, snapshot.Freshness(Start.AddMinutes(3), TimeSpan.FromMinutes(3)));
        Assert.Null(Assert.Single(store.ReadAlerts()).RecoveredAt);

        store.Record("unit", Start.AddMinutes(4), new(AttemptOutcome.Observed, DeviceCondition.Healthy));
        Assert.Equal(Start.AddMinutes(4), Assert.Single(store.ReadAlerts()).RecoveredAt);
        Assert.Contains(store.ReadEvents("unit"), audit => audit.Kind == "CollectionRecovered");
        Assert.Contains(store.ReadEvents("unit"), audit => audit.Kind == "DeviceRecovered");
    }

    [Fact]
    public void RetentionKeepsLastGoodObservationAndMostRecentFailure()
    {
        using var directory = new TemporaryDirectory();
        var store = new MonitoringStore(directory.FilePath("telemetry.db"));
        store.Migrate();
        store.Record("unit", Start, new(AttemptOutcome.Observed, DeviceCondition.Healthy));
        store.Record("unit", Start.AddMinutes(1), new(AttemptOutcome.Observed, DeviceCondition.Attention));
        store.Record("unit", Start.AddMinutes(2), new(AttemptOutcome.TimedOut, DeviceCondition.Unknown));
        store.PurgeBefore(Start.AddDays(2));

        Assert.Equal(2, store.ReadHistory("unit").Count);
        Assert.Equal(Start.AddMinutes(1), store.ReadSnapshots(["unit"])["unit"].LastObservation?.At);
        Assert.Empty(store.ReadEvents("unit"));
        Assert.Null(Assert.Single(store.ReadAlerts()).RecoveredAt);
    }

    [Fact]
    public void SuspicionsRequireComparableMeasuredLevelsAndNoReset()
    {
        ProbeResult Reading(int? value, int capacity, long uptime, string supply = "Black") => new(AttemptOutcome.Observed,
            DeviceCondition.Healthy, Metrics: JsonSerializer.SerializeToElement(new
            {
                uptimeTicks = uptime,
                supplies = new[] { new { key = supply, instanceId = "1", capacity, percent = value } }
            }));
        var earlier = Reading(35, 100, 200);
        Assert.Equal("Black", Assert.Single(ReplacementRule.SuspectedSupplies(earlier, Reading(90, 100, 210))));
        Assert.Empty(ReplacementRule.SuspectedSupplies(earlier, Reading(90, 100, 10)));
        Assert.Empty(ReplacementRule.SuspectedSupplies(earlier, Reading(90, 150, 210)));
        Assert.Empty(ReplacementRule.SuspectedSupplies(Reading(null, 100, 200), Reading(90, 100, 210)));
        Assert.Empty(ReplacementRule.SuspectedSupplies(Reading(5, 100, 200), Reading(90, 100, 210), 5));
        Assert.Equal("Black", Assert.Single(ReplacementRule.AcceptableSupplies(Reading(5, 100, 200), Reading(90, 100, 210), 5)));
        Assert.Equal("ImagingUnit", Assert.Single(ReplacementRule.SuspectedSupplies(
            Reading(6, 100, 200, "ImagingUnit"), Reading(90, 100, 210, "ImagingUnit"), 5)));
    }

    [Fact]
    public void BackupAndRestoreKeepAValidDatabaseAndRejectUnknownFiles()
    {
        using var directory = new TemporaryDirectory();
        var database = directory.FilePath("inventory.db");
        var backup = directory.FilePath("backup.db");
        var bogus = directory.FilePath("not-a-backup.txt");
        var inventory = new SqliteInventory(database);
        var sample = new InventoryDevice("printer-a", "printers", "printer", "Example", "192.0.2.50", "A");
        inventory.Initialize([sample]);
        new MonitoringStore(database).Migrate();
        AdminCommands.Backup(database, backup);
        var extra = sample with { Id = "printer-b", Address = "192.0.2.51" };
        inventory.Initialize([extra]);
        Assert.Equal(2, inventory.ReadAll().Count);
        AdminCommands.Restore(backup, database);
        Assert.Equal(sample, Assert.Single(inventory.ReadAll()));
        Assert.Single(Directory.EnumerateFiles(directory.Path, "*.pre-restore-*"));
        File.WriteAllText(bogus, "this is not a FleetWatch database");
        Assert.ThrowsAny<Exception>(() => AdminCommands.Restore(bogus, database));
        Assert.Equal(sample, Assert.Single(inventory.ReadAll()));
    }

    [Fact]
    public void ExternalSettingsAreValidatedAndDoNotOverwriteConcurrentEdits()
    {
        using var directory = new TemporaryDirectory();
        var path = directory.FilePath("deployment.json");
        File.WriteAllText(path, """{ "FleetWatch": { "Branding": { "OrganizationName": "Example Lab" } } }""");
        var file = new DeploymentSettingsFile(path);
        var editable = file.Read();
        Assert.Throws<InvalidOperationException>(() => file.Save(editable with { Warning = 4, Critical = 8 }));
        Assert.True(file.Save(editable with { PrinterInterval = 120 }));
        Assert.Equal(120, file.Read().PrinterInterval);
        Assert.Contains("Example Lab", File.ReadAllText(path));
        Assert.False(file.Save(editable with { PrinterInterval = 180 }));
        Assert.Equal(120, file.Read().PrinterInterval);
    }
}
