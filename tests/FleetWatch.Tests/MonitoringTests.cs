using FleetWatch.Core.Monitoring;

namespace FleetWatch.Tests;

public sealed class MonitoringTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Threshold = TimeSpan.FromMinutes(3);

    [Fact]
    public void FailedAttemptWithoutPreviousObservationLeavesFreshnessUnknown()
    {
        var state = CollectionState<int>.Empty.RecordFailure(Start, AttemptOutcome.AccessDenied);
        Assert.Equal(AttemptOutcome.AccessDenied, state.LastAttempt?.Outcome);
        Assert.Null(state.LastSuccess);
        Assert.Equal(ObservationFreshness.Unknown, state.FreshnessAt(Start, Threshold));
    }

    [Fact]
    public void FailureKeepsPreviousMeasurementAndCannotRefreshItsTimestamp()
    {
        var initial = CollectionState<int>.Empty.RecordObservation(Start, DeviceCondition.Healthy, 85);
        var later = initial.RecordFailure(Start.AddMinutes(5), AttemptOutcome.TimedOut);
        Assert.Equal(AttemptOutcome.TimedOut, later.LastAttempt?.Outcome);
        Assert.Equal(Start.AddMinutes(5), later.LastAttempt?.At);
        Assert.Equal(initial.LastSuccess, later.LastSuccess);
        Assert.Equal(ObservationFreshness.Stale, later.FreshnessAt(Start.AddMinutes(5), Threshold));
    }

    [Fact]
    public void FreshnessChangesAtThresholdAndRecoveryRetainsMeasuredZero()
    {
        var initial = CollectionState<int>.Empty.RecordObservation(Start, DeviceCondition.Attention, 1);
        Assert.Equal(ObservationFreshness.Current, initial.FreshnessAt(Start.AddSeconds(179), Threshold));
        Assert.Equal(ObservationFreshness.Stale, initial.FreshnessAt(Start.Add(Threshold), Threshold));
        Assert.Equal(ObservationFreshness.Unknown, initial.FreshnessAt(Start.AddSeconds(-1), Threshold));

        var recovered = initial.RecordFailure(Start.AddMinutes(4), AttemptOutcome.Error)
            .RecordObservation(Start.AddMinutes(5), DeviceCondition.Attention, 0);
        Assert.Equal(0, recovered.LastSuccess?.Value);
        Assert.Equal(AttemptOutcome.Observed, recovered.LastAttempt?.Outcome);
        Assert.Equal(ObservationFreshness.Current, recovered.FreshnessAt(Start.AddMinutes(5), Threshold));
    }

    [Fact]
    public void RejectsOutOfOrderAttemptsAndObservedAsFailure()
    {
        var state = CollectionState<int>.Empty.RecordObservation(Start, DeviceCondition.Healthy, 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => state.RecordFailure(Start.AddSeconds(-1), AttemptOutcome.Error));
        Assert.Throws<ArgumentOutOfRangeException>(() => state.RecordFailure(Start, AttemptOutcome.Observed));
    }
}
