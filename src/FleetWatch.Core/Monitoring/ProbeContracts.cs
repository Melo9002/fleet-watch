using System.Text.Json;

namespace FleetWatch.Core.Monitoring;

public interface IMonitorProbe
{
    string Module { get; }

    Task<ProbeResult> CollectAsync(InventoryDevice device, CancellationToken cancellationToken);
}

public sealed record ProbeResult(AttemptOutcome Outcome, DeviceCondition Condition, string? Reason = null,
    int? LatencyMs = null, JsonElement? Metrics = null);

public sealed record StoredAttempt(long Id, string DeviceId, DateTimeOffset At, ProbeResult Result);

public sealed record DeviceSnapshot(StoredAttempt? LastAttempt, StoredAttempt? LastObservation)
{
    public ObservationFreshness Freshness(DateTimeOffset now, TimeSpan staleAfter) =>
        LastObservation is null || now < LastObservation.At ? ObservationFreshness.Unknown :
        now - LastObservation.At >= staleAfter ? ObservationFreshness.Stale : ObservationFreshness.Current;
}

public sealed record CollectorRun(string Module, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt,
    int? Successful, int? Unsuccessful, string? Failure, bool Synthetic, DateTimeOffset? LastCompleted = null);

public sealed record DeviceEvent(long Id, string DeviceId, string Kind, string? Detail, DateTimeOffset At,
    EventCertainty Certainty);

public sealed record OperationalAlert(string DeviceId, DateTimeOffset OpenedAt, DateTimeOffset? RecoveredAt,
    DeviceCondition Condition, string? Reason);
