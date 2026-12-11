using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using FleetWatch.Core.Monitoring;

namespace FleetWatch.Web.Maintenance;

public sealed class StationRestartTransport : IRestartTransport
{
    private readonly ConcurrentDictionary<string, Guid> syntheticBoots = new(StringComparer.Ordinal);

    public Task<RestartStatus> ExecuteAsync(RestartMode mode, InventoryDevice target, Guid requestId,
        CancellationToken cancellationToken)
    {
        if (mode == RestartMode.Windows)
        {
            return ExecuteWindowsAsync(target.Address, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        syntheticBoots[target.Id] = requestId;
        return Task.FromResult(RestartStatus.Executed);
    }

    public bool CanVerify(RestartMode mode) => mode == RestartMode.Synthetic;

    public Task<bool> VerifyAsync(RestartMode mode, InventoryDevice target, Guid requestId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(mode == RestartMode.Synthetic &&
            syntheticBoots.TryGetValue(target.Id, out var bootId) && bootId == requestId);
    }

    public static bool IsAllowedAddress(string value)
    {
        if (!IPAddress.TryParse(value, out var address) || address.AddressFamily != AddressFamily.InterNetwork ||
            !string.Equals(value, address.ToString(), StringComparison.Ordinal))
        {
            return false;
        }

        var octets = address.GetAddressBytes();
        return octets[0] is > 0 and < 224 and not 127 && octets[3] is > 0 and < 255;
    }

    private static async Task<RestartStatus> ExecuteWindowsAsync(string address, CancellationToken stoppingToken)
    {
        if (!OperatingSystem.IsWindows() || !IsAllowedAddress(address))
        {
            return RestartStatus.Failed;
        }

        stoppingToken.ThrowIfCancellationRequested();
        var systemFolder = Environment.GetFolderPath(Environment.SpecialFolder.System);
        if (string.IsNullOrEmpty(systemFolder))
        {
            return RestartStatus.Failed;
        }

        var shell = Path.Combine(systemFolder, "WindowsPowerShell", "v1.0", "powershell.exe");
        var launch = new ProcessStartInfo(shell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in new[]
        {
            "-NoLogo", "-NoProfile", "-NonInteractive", "-Command",
            "Restart-Computer -ComputerName $env:FLEETWATCH_RESTART_TARGET -ErrorAction Stop"
        })
        {
            launch.ArgumentList.Add(argument);
        }

        launch.Environment["FLEETWATCH_RESTART_TARGET"] = address;
        using var process = new Process { StartInfo = launch };
        try
        {
            if (!process.Start())
            {
                return RestartStatus.Failed;
            }
        }
        catch (Win32Exception)
        {
            return RestartStatus.Failed;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            var exitAndDrain = Task.WhenAll(process.WaitForExitAsync(timeout.Token),
                process.StandardOutput.BaseStream.CopyToAsync(Stream.Null, timeout.Token),
                process.StandardError.BaseStream.CopyToAsync(Stream.Null, timeout.Token));
            await exitAndDrain.WaitAsync(timeout.Token);
            return process.ExitCode == 0 ? RestartStatus.Executed : RestartStatus.Failed;
        }
        catch (OperationCanceledException)
        {
            try
            {
                if (!process.HasExited)
                {
                    process.Kill(entireProcessTree: true);
                }
            }
            catch (Exception error) when (error is InvalidOperationException or Win32Exception)
            {
                // A local process result cannot establish whether a remote operation reached the target.
            }

            return RestartStatus.OutcomeUnknown;
        }
    }
}
