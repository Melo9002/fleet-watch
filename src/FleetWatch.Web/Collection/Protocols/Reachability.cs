using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using FleetWatch.Core.Monitoring;

namespace FleetWatch.Web.Collection.Protocols;

public static class ProbeTarget
{
    public static bool TryParse(string? value, out IPAddress address)
    {
        address = IPAddress.None;
        if (value is null || value.Contains('%') || !IPAddress.TryParse(value, out var parsed) ||
            IPAddress.IsLoopback(parsed))
        {
            return false;
        }

        if (parsed.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = parsed.GetAddressBytes();
            if (value != parsed.ToString() || bytes[0] is 0 or >= 224 || bytes[3] is 0 or 255)
            {
                return false;
            }
        }
        else if (parsed.AddressFamily != AddressFamily.InterNetworkV6 || parsed.Equals(IPAddress.IPv6Any) ||
            parsed.IsIPv6LinkLocal || parsed.IsIPv6Multicast || parsed.IsIPv4MappedToIPv6)
        {
            return false;
        }

        address = parsed;
        return true;
    }
}

public sealed record ReachabilityReading(string Status, int? LatencyMs, AttemptOutcome Outcome);

public interface IReachabilityProbe
{
    Task<ReachabilityReading> CheckAsync(IPAddress address, CancellationToken cancellationToken);
}

public sealed class IcmpReachabilityProbe(ProtocolProbeSettings settings) : IReachabilityProbe
{
    public async Task<ReachabilityReading> CheckAsync(IPAddress address, CancellationToken cancellationToken)
    {
        using var ping = new Ping();
        try
        {
            var reply = await ping.SendPingAsync(address, TimeSpan.FromMilliseconds(settings.ReachabilityTimeoutMilliseconds),
                cancellationToken: cancellationToken);
            return reply.Status switch
            {
                IPStatus.Success => new("Reachable", (int)Math.Clamp(reply.RoundtripTime, 0, int.MaxValue), AttemptOutcome.Observed),
                IPStatus.TimedOut => new("NoReply", null, AttemptOutcome.TimedOut),
                IPStatus.DestinationHostUnreachable or IPStatus.DestinationNetworkUnreachable =>
                    new("Unreachable", null, AttemptOutcome.Error),
                _ => new("Unobserved", null, AttemptOutcome.Error)
            };
        }
        catch (PingException)
        {
            return new("Unobserved", null, AttemptOutcome.Error);
        }
    }
}
