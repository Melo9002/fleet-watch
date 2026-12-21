using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using FleetWatch.Core.Monitoring;
using Lextm.SharpSnmpLib;
using Lextm.SharpSnmpLib.Messaging;

namespace FleetWatch.Web.Collection.Protocols;

public sealed record PrinterMibSupply(string InstanceId, int? SupplyType, int? Class, string? Colorant,
    string? Description, int? Unit, int? Capacity, int? Level);

public sealed record PrinterMibResult(AttemptOutcome Outcome, string? Reason, IReadOnlyList<PrinterMibSupply> Supplies,
    uint? UptimeTicks = null);

public interface IPrinterMibReader
{
    Task<PrinterMibResult> ReadAsync(IPAddress address, CancellationToken cancellationToken);
}

public sealed class SnmpPrinterMibReader(ProtocolProbeSettings settings, Func<string?>? readCommunity = null) : IPrinterMibReader
{
    // RFC 3805 converts supply and colorant tables by their composite row indices.
    private const string SupplyPrefix = "1.3.6.1.2.1.43.11.1.1.";
    private const string ColorValue = "1.3.6.1.2.1.43.12.1.1.4";
    private const string SysUptime = "1.3.6.1.2.1.1.3.0";
    private const int MaxWalkSteps = 64;
    private static readonly string[] Columns =
    [
        SupplyPrefix + "3", SupplyPrefix + "4", SupplyPrefix + "5", SupplyPrefix + "6",
        SupplyPrefix + "7", SupplyPrefix + "8", SupplyPrefix + "9", ColorValue
    ];

    public async Task<PrinterMibResult> ReadAsync(IPAddress address, CancellationToken cancellationToken)
    {
        var credential = readCommunity == null ? Environment.GetEnvironmentVariable("FLEETWATCH_SNMP_COMMUNITY") : readCommunity();
        if (string.IsNullOrWhiteSpace(credential) || credential.Length > 256)
        {
            return new(AttemptOutcome.Error, "SnmpNotConfigured", []);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(settings.InventoryQueryTimeoutSeconds));
        var endpoint = new IPEndPoint(address, settings.SnmpPort);
        var community = new OctetString(credential);
        try
        {
            var uptimeRequest = new GetRequestMessage(NewRequestId(), VersionCode.V2, community,
                [new Variable(new ObjectIdentifier(SysUptime))]);
            var uptimeResponse = await uptimeRequest.GetResponseAsync(endpoint, deadline.Token);
            CheckResponse(uptimeResponse);
            var uptime = (uptimeResponse.Variables().FirstOrDefault()?.Data as TimeTicks)?.ToUInt32();

            var cursors = Columns.Select(column => new ColumnCursor(column)).ToList();
            var values = Columns.ToDictionary(column => column, _ => new Dictionary<string, ISnmpData>(StringComparer.Ordinal));
            for (var step = 0; cursors.Count > 0 && step < MaxWalkSteps; step++)
            {
                var request = new GetNextRequestMessage(NewRequestId(), VersionCode.V2, community,
                    cursors.Select(cursor => new Variable(cursor.Next)).ToList());
                var response = await request.GetResponseAsync(endpoint, deadline.Token);
                CheckResponse(response);
                AdvanceColumns(cursors, values, response.Variables());
            }

            if (cursors.Count > 0)
            {
                return new(AttemptOutcome.Error, "SnmpTableLimit", []);
            }

            return new(AttemptOutcome.Observed, null, ReadRows(values), uptime);
        }
        catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
            (error is OperationCanceledException or System.TimeoutException || deadline.IsCancellationRequested))
        {
            return new(AttemptOutcome.TimedOut, "SnmpTimedOut", []);
        }
        catch (UnauthorizedAccessException)
        {
            return new(AttemptOutcome.AccessDenied, "SnmpAccessDenied", []);
        }
        catch (Exception error) when (error is SocketException or InvalidDataException or SnmpException or ArgumentException)
        {
            return new(AttemptOutcome.Error, "SnmpQueryError", []);
        }
    }

    private static int NewRequestId() => RandomNumberGenerator.GetInt32(1, int.MaxValue);

    private static void CheckResponse(ISnmpMessage response)
    {
        var status = (ErrorCode)response.Pdu().ErrorStatus.ToInt32();
        if (status is ErrorCode.NoAccess or ErrorCode.AuthorizationError)
        {
            throw new UnauthorizedAccessException();
        }

        if (status != ErrorCode.NoError)
        {
            throw new InvalidDataException("SNMP query returned an error.");
        }
    }

    private static void AdvanceColumns(List<ColumnCursor> cursors, Dictionary<string, Dictionary<string, ISnmpData>> values,
        IList<Variable> response)
    {
        if (response.Count != cursors.Count)
        {
            throw new InvalidDataException("SNMP response contains a different number of variables.");
        }

        for (var index = cursors.Count - 1; index >= 0; index--)
        {
            var cursor = cursors[index];
            var variable = response[index];
            var oid = variable.Id.ToString().TrimStart('.');
            if (variable.Data.TypeCode is SnmpType.EndOfMibView or SnmpType.NoSuchObject or SnmpType.NoSuchInstance ||
                !oid.StartsWith(cursor.Column + ".", StringComparison.Ordinal))
            {
                cursors.RemoveAt(index);
                continue;
            }

            if (variable.Id.CompareTo(cursor.Next) <= 0)
            {
                throw new InvalidDataException("SNMP agent returned a non-increasing identifier.");
            }

            var row = oid[(cursor.Column.Length + 1)..];
            values[cursor.Column][row] = variable.Data;
            cursor.Next = variable.Id;
        }
    }

    private static PrinterMibSupply[] ReadRows(Dictionary<string, Dictionary<string, ISnmpData>> values)
    {
        int? Integer(string column, string row) =>
            (values[column].GetValueOrDefault(row) as Integer32)?.ToInt32();
        string? Text(string column, string row) =>
            (values[column].GetValueOrDefault(row) as OctetString)?.ToString();

        return values[SupplyPrefix + "5"].Keys
            .Where(row => row.Count(c => c == '.') == 1)
            .Select(row =>
            {
                var colorIndex = Integer(SupplyPrefix + "3", row);
                var color = colorIndex > 0 ? Text(ColorValue, $"{row.Split('.')[0]}.{colorIndex}") : null;
                return new PrinterMibSupply(row, Integer(SupplyPrefix + "5", row), Integer(SupplyPrefix + "4", row),
                    color, Text(SupplyPrefix + "6", row), Integer(SupplyPrefix + "7", row),
                    Integer(SupplyPrefix + "8", row), Integer(SupplyPrefix + "9", row));
            })
            .ToArray();
    }

    private sealed class ColumnCursor(string column)
    {
        public string Column { get; } = column;
        public ObjectIdentifier Next { get; set; } = new(column);
    }
}
