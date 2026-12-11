using FleetWatch.Core.Monitoring;

namespace FleetWatch.Web.Maintenance;

public enum RestartMode { Synthetic, Windows }
public enum RestartStatus { Requested, Executed, Failed, Verified, OutcomeUnknown }
public enum RestartResult { Accepted, Disabled, InvalidConfirmation, TargetUnavailable, CooldownOrDuplicate }

public sealed class MaintenanceSettings
{
    public bool EnableSyntheticRestart { get; set; }
    public bool EnableLiveWindowsRestart { get; set; }
    public Dictionary<string, string> LiveTargets { get; set; } = new(StringComparer.Ordinal);
}

public sealed record RestartPreview(InventoryDevice Target, string Token);

public sealed record RestartOperation(Guid Id, string DeviceId, string DeviceName, string Actor, RestartMode Mode,
    RestartStatus Status, DateTimeOffset RequestedAt, DateTimeOffset UpdatedAt);

public sealed record RestartAuditEvent(RestartStatus Status, DateTimeOffset At);

public interface IRestartTransport
{
    Task<RestartStatus> ExecuteAsync(RestartMode mode, InventoryDevice target, Guid requestId,
        CancellationToken cancellationToken);

    bool CanVerify(RestartMode mode);

    Task<bool> VerifyAsync(RestartMode mode, InventoryDevice target, Guid requestId, CancellationToken cancellationToken);
}
