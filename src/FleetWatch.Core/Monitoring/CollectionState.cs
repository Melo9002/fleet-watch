namespace FleetWatch.Core.Monitoring;

public enum DeviceCondition { Healthy, Attention, Failed, Unknown }
public enum AttemptOutcome { Observed, TimedOut, AccessDenied, Error }
public enum ObservationFreshness { Unknown, Current, Stale }
public enum CollectorAvailability { Unknown, Available, Unavailable }
public enum EventCertainty { Suspected, Confirmed }

public sealed record MonitoringEvent(string DeviceId, string Kind, DateTimeOffset RecordedAt, EventCertainty Certainty);
public sealed record CollectorStatus(CollectorAvailability Availability, DateTimeOffset? CheckedAt);
public sealed record CollectionAttempt(DateTimeOffset At, AttemptOutcome Outcome);
public sealed record Observation<T>(DateTimeOffset At, DeviceCondition Condition, T Value);

public sealed class CollectionState<T> where T : notnull
{
    public static CollectionState<T> Empty { get; } = new(null, null);

    public CollectionAttempt? LastAttempt { get; }
    public Observation<T>? LastSuccess { get; }

    private CollectionState(CollectionAttempt? lastAttempt, Observation<T>? lastSuccess)
    {
        LastAttempt = lastAttempt;
        LastSuccess = lastSuccess;
    }

    public CollectionState<T> RecordObservation(DateTimeOffset at, DeviceCondition condition, T value)
    {
        EnsureChronological(at);
        ArgumentNullException.ThrowIfNull(value);
        return new(new(at, AttemptOutcome.Observed), new(at, condition, value));
    }

    public CollectionState<T> RecordFailure(DateTimeOffset at, AttemptOutcome outcome)
    {
        EnsureChronological(at);
        if (outcome is not (AttemptOutcome.TimedOut or AttemptOutcome.AccessDenied or AttemptOutcome.Error))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome), "Expected a failed collection attempt.");
        }

        return new(new(at, outcome), LastSuccess);
    }

    public ObservationFreshness FreshnessAt(DateTimeOffset now, TimeSpan staleAfter)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(staleAfter, TimeSpan.Zero);
        if (LastSuccess is null || now < LastSuccess.At)
        {
            return ObservationFreshness.Unknown;
        }

        return now - LastSuccess.At >= staleAfter ? ObservationFreshness.Stale : ObservationFreshness.Current;
    }

    private void EnsureChronological(DateTimeOffset at)
    {
        if (LastAttempt is not null && at < LastAttempt.At)
        {
            throw new ArgumentOutOfRangeException(nameof(at), "Attempts must be recorded in chronological order.");
        }
    }
}
