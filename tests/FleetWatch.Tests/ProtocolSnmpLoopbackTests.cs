using System.Net;
using System.Net.Sockets;
using FleetWatch.Core.Monitoring;
using FleetWatch.Web.Collection.Protocols;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;
using Lextm.SharpSnmpLib.Security;

namespace FleetWatch.Tests;

public sealed class ProtocolSnmpLoopbackTests
{
    [Fact]
    public async Task ReadsCompositeIndexesFromAnEphemeralLocalSnmpAgent()
    {
        const string environmentName = "FLEETWATCH_SNMP_COMMUNITY";
        const string demoCredential = "synthetic-read-token";
        var original = Environment.GetEnvironmentVariable(environmentName);
        using var fixture = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));

        var targetPort = ((IPEndPoint)fixture.Client.LocalEndPoint!).Port;
        var reader = new SnmpPrinterMibReader(new ProtocolProbeSettings { SnmpPort = targetPort });
        var responder = ServeThreeRequestsAsync(fixture, new OctetString(demoCredential), stop.Token);
        try
        {
            Environment.SetEnvironmentVariable(environmentName, demoCredential);
            // Only the low-level reader can address loopback. Inventory probes reject loopback addresses.
            var observed = await reader.ReadAsync(IPAddress.Loopback, stop.Token);
            Assert.Equal(AttemptOutcome.Observed, observed.Outcome);
            Assert.Equal(12000u, observed.UptimeTicks);
            var row = Assert.Single(observed.Supplies);
            Assert.Equal("5.2", row.InstanceId);
            Assert.Equal("cyan", row.Colorant);
            Assert.Equal(50, row.Level);
            await responder;
        }
        finally
        {
            Environment.SetEnvironmentVariable(environmentName, original);
            await stop.CancelAsync();
            try
            {
                await responder;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // A read failure can stop the fixture before it receives all requests.
            }
        }
    }

    private static async Task ServeThreeRequestsAsync(UdpClient agent, OctetString community, CancellationToken stopping)
    {
        const string prefix = "1.3.6.1.2.1.43.11.1.1.";
        const string uptime = "1.3.6.1.2.1.1.3.0";
        var variables = new[]
        {
            Entry(uptime, new TimeTicks(12000u)),
            Entry(prefix + "3.5.2", new Integer32(99)),
            Entry(prefix + "4.5.2", new Integer32(3)),
            Entry(prefix + "5.5.2", new Integer32(21)),
            Entry(prefix + "6.5.2", new OctetString("Synthetic cartridge")),
            Entry(prefix + "7.5.2", new Integer32(19)),
            Entry(prefix + "8.5.2", new Integer32(100)),
            Entry(prefix + "9.5.2", new Integer32(50)),
            Entry("1.3.6.1.2.1.43.12.1.1.4.5.99", new OctetString("cyan"))
        }.OrderBy(variable => variable.Id).ToArray();

        for (var round = 0; round < 3; round++)
        {
            var packet = await agent.ReceiveAsync(stopping);
            var request = Assert.Single(MessageFactory.ParseMessages(packet.Buffer, new UserRegistry()));
            Assert.Equal(VersionCode.V2, request.Version);
            Assert.Equal(community, request.Community());
            Assert.Equal(round == 0 ? SnmpType.GetRequestPdu : SnmpType.GetNextRequestPdu, request.TypeCode());
            var reply = request.Variables().Select(requested => round == 0
                ? variables.Single(candidate => candidate.Id.Equals(requested.Id))
                : variables.FirstOrDefault(candidate => candidate.Id.CompareTo(requested.Id) > 0) ??
                    new Variable(requested.Id, new EndOfMibView())).ToArray();
            var message = new ResponseMessage(request.RequestId(), VersionCode.V2, community,
                ErrorCode.NoError, 0, reply);
            await agent.SendAsync(message.ToBytes(), packet.RemoteEndPoint, stopping);
        }
    }

    private static Variable Entry(string oid, ISnmpData data) => new(new ObjectIdentifier(oid), data);
}
