using System.Text;
using FleetWatch.Core.Monitoring;
using Microsoft.VisualBasic.FileIO;

namespace FleetWatch.Web.Inventory;

public sealed record InventoryImport(IReadOnlyList<InventoryDevice> Devices, string? Error = null, int? Row = null);

public static class InventoryCsv
{
    public const int MaximumBytes = 512 * 1024;
    public const int MaximumRows = 500;
    private static readonly string[] Header = ["id", "module", "category", "name", "address", "location"];
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static async Task<InventoryImport> ReadAsync(Stream source, CancellationToken cancellationToken = default)
    {
        var buffer = new byte[MaximumBytes + 1];
        var length = await source.ReadAtLeastAsync(buffer, buffer.Length, false, cancellationToken);
        if (length > MaximumBytes)
        {
            return new([], "CsvSize");
        }

        string csv;
        try
        {
            csv = StrictUtf8.GetString(buffer, 0, length).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return new([], "CsvEncoding");
        }

        using var parser = new TextFieldParser(new StringReader(csv)) { TrimWhiteSpace = false };
        parser.SetDelimiters(",");
        try
        {
            if (parser.EndOfData || !Header.SequenceEqual(parser.ReadFields() ?? [], StringComparer.OrdinalIgnoreCase))
            {
                return new([], "CsvHeader");
            }

            var devices = new List<InventoryDevice>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            while (!parser.EndOfData)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var row = devices.Count + 2;
                if (devices.Count == MaximumRows)
                {
                    return new([], "CsvRows");
                }

                var values = parser.ReadFields() ?? [];
                if (values.Length != Header.Length)
                {
                    return new([], "CsvColumns", row);
                }

                var error = InventoryValidation.Validate(new()
                {
                    Id = values[0],
                    Module = values[1],
                    Category = values[2],
                    Name = UndoSpreadsheetEscape(values[3]),
                    Address = values[4],
                    Location = UndoSpreadsheetEscape(values[5])
                }, out var device);
                if (device is null)
                {
                    return new([], error, row);
                }

                if (!ids.Add(device.Id))
                {
                    return new([], "DuplicateId", row);
                }

                devices.Add(device);
            }

            return devices.Count == 0 ? new([], "CsvEmpty") : new(devices);
        }
        catch (MalformedLineException)
        {
            return new([], "CsvMalformed");
        }
    }

    public static async Task WriteAsync(Stream destination, IEnumerable<InventoryDevice> devices, CancellationToken cancellationToken = default)
    {
        await using var output = new StreamWriter(destination, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true)
        {
            NewLine = "\r\n"
        };
        await output.WriteLineAsync(string.Join(',', Header).AsMemory(), cancellationToken);
        foreach (var device in devices)
        {
            string[] values = [device.Id, device.Module, device.Category, device.Name, device.Address, device.Location];
            await output.WriteLineAsync(string.Join(',', values.Select(EscapeField)).AsMemory(), cancellationToken);
        }
    }

    private static bool FormulaPrefix(string value) =>
        value.StartsWith('\t') || value.StartsWith('\r') || value.StartsWith('\n') ||
        value.AsSpan().TrimStart() is { IsEmpty: false } text && text[0] is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠';

    private static string EscapeField(string value)
    {
        var safe = value.StartsWith('\'') || FormulaPrefix(value) ? "'" + value : value;
        return '"' + safe.Replace("\"", "\"\"", StringComparison.Ordinal) + '"';
    }

    private static string UndoSpreadsheetEscape(string value) =>
        value.Length > 1 && value[0] == '\'' && (value[1] == '\'' || FormulaPrefix(value[1..])) ? value[1..] : value;
}
