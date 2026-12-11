using System.Security.Cryptography;
using System.Text.Json;
using FleetWatch.Core.Modules.Totems;
using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
using FleetWatch.Web.Configuration;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FleetWatch.Web.Maintenance;

public sealed class MaintenanceService(
    FleetWatchSettings application,
    MaintenanceSettings settings,
    SqliteInventory inventory,
    RestartAudit audit,
    IRestartTransport transport,
    IDataProtectionProvider dataProtection,
    TimeProvider clock,
    IHostApplicationLifetime lifetime,
    ILogger<MaintenanceService> logger)
{
    private static readonly TimeSpan ConfirmationWindow = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan StationCooldown = TimeSpan.FromMinutes(2);
    private readonly IDataProtector protector = dataProtection.CreateProtector("FleetWatch.Maintenance.Restart.v1");

    public RestartMode? Mode => application.DemoMode
        ? settings.EnableSyntheticRestart ? RestartMode.Synthetic : null
        : settings.EnableLiveWindowsRestart && OperatingSystem.IsWindows() && settings.LiveTargets.Count > 0
            ? RestartMode.Windows : null;

    public IReadOnlyList<InventoryDevice> Targets => Mode is { } mode
        ? inventory.ReadAll().Where(device => IsEligible(device, mode)).ToArray()
        : [];

    public RestartPreview? Preview(string? id, string? actor)
    {
        if (Mode is not { } mode || !IsValidActor(actor) || string.IsNullOrEmpty(id) || id.Length > 128 ||
            FindTarget(id, mode) is not { } target)
        {
            return null;
        }

        var confirmation = new Confirmation(Guid.NewGuid(), target.Id, target.Name, target.Address, actor!, mode,
            clock.GetUtcNow() + ConfirmationWindow);
        return new(target, protector.Protect(JsonSerializer.Serialize(confirmation)));
    }

    public async Task<RestartResult> RequestAsync(string? token, string? confirmedName, string? actor)
    {
        if (Mode is not { } mode)
        {
            return RestartResult.Disabled;
        }

        var now = clock.GetUtcNow();
        if (!IsValidActor(actor) || ReadConfirmation(token) is not { } confirmation ||
            confirmation.Actor != actor || confirmation.Mode != mode || confirmation.ExpiresAt <= now ||
            !string.Equals(confirmedName, confirmation.Name, StringComparison.Ordinal))
        {
            return RestartResult.InvalidConfirmation;
        }

        if (FindTarget(confirmation.TargetId, mode) is not { } target ||
            target.Name != confirmation.Name || target.Address != confirmation.Address)
        {
            return RestartResult.TargetUnavailable;
        }

        var requestId = confirmation.Id;
        if (!audit.TryRequest(new(requestId, target.Id, target.Name, actor!, mode, RestartStatus.Requested, now, now),
            StationCooldown))
        {
            return RestartResult.CooldownOrDuplicate;
        }

        // Use host shutdown, rather than browser disconnect, to cancel dispatch after acceptance.
        // A disconnected client can recover the final status from the persisted audit.
        var stopping = lifetime.ApplicationStopping;
        RestartStatus status;
        try
        {
            status = await transport.ExecuteAsync(mode, target, requestId, stopping);
        }
        catch (Exception error)
        {
            logger.LogWarning("Restart {RequestId} has an unknown dispatch outcome ({ErrorType}).",
                requestId, error.GetType().Name);
            status = RestartStatus.OutcomeUnknown;
        }

        if (status is not (RestartStatus.Executed or RestartStatus.Failed or RestartStatus.OutcomeUnknown))
        {
            status = RestartStatus.OutcomeUnknown;
        }

        audit.Transition(requestId, RestartStatus.Requested, status, clock.GetUtcNow());
        if (status == RestartStatus.Executed && transport.CanVerify(mode))
        {
            bool verified;
            try
            {
                verified = await transport.VerifyAsync(mode, target, requestId, stopping);
            }
            catch (Exception error)
            {
                logger.LogWarning("Restart {RequestId} could not be verified ({ErrorType}).",
                    requestId, error.GetType().Name);
                verified = false;
            }

            if (verified)
            {
                audit.Transition(requestId, RestartStatus.Executed, RestartStatus.Verified, clock.GetUtcNow());
            }
        }

        logger.LogInformation("Restart {RequestId} audit recorded for mode {RestartMode}.", requestId, mode);
        return RestartResult.Accepted;
    }

    private static bool IsValidActor(string? actor) => !string.IsNullOrWhiteSpace(actor) && actor.Length <= 128;

    private InventoryDevice? FindTarget(string id, RestartMode mode) =>
        inventory.ReadAll().FirstOrDefault(device => device.Id == id && IsEligible(device, mode));

    private bool IsEligible(InventoryDevice device, RestartMode mode)
    {
        if (device.Module != TotemModule.Id || device.Category is not (TotemModule.Totem or TotemModule.Panel))
        {
            return false;
        }

        return mode == RestartMode.Synthetic ||
            (settings.LiveTargets.TryGetValue(device.Id, out var expected) && expected == device.Address &&
                StationRestartTransport.IsAllowedAddress(device.Address));
    }

    private Confirmation? ReadConfirmation(string? token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > 4096)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<Confirmation>(protector.Unprotect(token));
        }
        catch (Exception error) when (error is CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }

    private sealed record Confirmation(Guid Id, string TargetId, string Name, string Address, string Actor,
        RestartMode Mode, DateTimeOffset ExpiresAt);
}

public static class MaintenanceRegistration
{
    public static IServiceCollection AddStationMaintenance(this IServiceCollection services)
    {
        services.AddDataProtection();
        services.AddSingleton(provider =>
        {
            var settings = provider.GetRequiredService<IConfiguration>()
                .GetSection("FleetWatch:Maintenance").Get<MaintenanceSettings>() ?? new MaintenanceSettings();
            if (settings.LiveTargets.Count > 2000 ||
                settings.LiveTargets.Values.Distinct(StringComparer.Ordinal).Count() != settings.LiveTargets.Count)
            {
                throw new InvalidOperationException("Maintenance live targets must map to distinct physical addresses.");
            }
            return settings;
        });
        services.AddSingleton(provider => new RestartAudit(provider.GetRequiredService<FleetWatchSettings>().DatabasePath));
        services.TryAddSingleton<IRestartTransport, StationRestartTransport>();
        services.AddSingleton<MaintenanceService>();
        return services;
    }
}
