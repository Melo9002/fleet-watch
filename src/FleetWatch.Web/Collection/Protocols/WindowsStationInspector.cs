using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FleetWatch.Core.Modules.Totems;
using FleetWatch.Core.Monitoring;

namespace FleetWatch.Web.Collection.Protocols;

public sealed record StationCheck(ComponentState State, string? Reason = null);
public sealed record StationInspection(AttemptOutcome Outcome, string? Reason, StationCheck Session,
    StationCheck Application, StationCheck PrinterQueue);

public interface IWindowsStationInspector
{
    Task<StationInspection> InspectAsync(IPAddress address, TotemCheckProfile profile, CancellationToken cancellationToken);
}

public sealed partial class WindowsStationInspector(ProtocolProbeSettings settings) : IWindowsStationInspector
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    public async Task<StationInspection> InspectAsync(IPAddress address, TotemCheckProfile profile,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows())
        {
            return Failed(profile, AttemptOutcome.Error, "WmiUnsupportedPlatform");
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(settings.InventoryQueryTimeoutSeconds));
        var command = new ProcessStartInfo
        {
            FileName = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                "WindowsPowerShell", "v1.0", "powershell.exe"),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8
        };

        // Only static code is passed to PowerShell. Inputs are parsed as data and never interpolated into commands.
        command.ArgumentList.Add("-NoProfile");
        command.ArgumentList.Add("-NonInteractive");
        command.ArgumentList.Add("-EncodedCommand");
        command.ArgumentList.Add(EncodedInspection);
        command.Environment["FLEETWATCH_WMI_ADDRESS"] = address.ToString();
        command.Environment["FLEETWATCH_WMI_PROFILE"] = JsonSerializer.Serialize(profile, Json);
        command.Environment["FLEETWATCH_WMI_TIMEOUT"] =
            settings.InventoryQueryTimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        command.Environment.Remove("FLEETWATCH_SNMP_COMMUNITY");

        try
        {
            using var process = Process.Start(command);
            if (process is null)
            {
                return Failed(profile, AttemptOutcome.Error, "WmiHostUnavailable");
            }

            try
            {
                var stdout = process.StandardOutput.ReadToEndAsync(deadline.Token);
                var stderr = process.StandardError.ReadToEndAsync(deadline.Token);
                await process.WaitForExitAsync(deadline.Token);
                await Task.WhenAll(stdout, stderr);
                if (process.ExitCode != 0)
                {
                    return Failed(profile, AttemptOutcome.Error, "WmiQueryError");
                }

                var inspection = JsonSerializer.Deserialize<StationInspection>(await stdout, Json);
                return inspection is { Session: not null, Application: not null, PrinterQueue: not null }
                    ? inspection
                    : Failed(profile, AttemptOutcome.Error, "WmiInvalidResponse");
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                    await process.WaitForExitAsync(CancellationToken.None);
                }

                throw;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Failed(profile, AttemptOutcome.TimedOut, "WmiTimedOut");
        }
        catch (Win32Exception)
        {
            return Failed(profile, AttemptOutcome.Error, "WmiHostUnavailable");
        }
        catch (JsonException)
        {
            return Failed(profile, AttemptOutcome.Error, "WmiInvalidResponse");
        }
    }

    public static StationInspection Failed(TotemCheckProfile profile, AttemptOutcome outcome, string reason)
    {
        StationCheck FailedCheck(bool required) => required
            ? new(ComponentState.Unknown, reason)
            : new(ComponentState.NotApplicable);

        return new(outcome, reason, FailedCheck(profile.InspectSession), FailedCheck(profile.ExpectedProcesses.Length > 0),
            FailedCheck(profile.ExpectedPrinterQueue is not null));
    }
}
