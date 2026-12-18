using System.Text;
using FleetWatch.Core.Monitoring;
using FleetWatch.Web.Collection.Protocols;
using Microsoft.VisualBasic.FileIO;

namespace FleetWatch.Web.Inventory;

public sealed record InventoryImport(IReadOnlyList<InventoryDevice> Devices, string? Error = null, int? Row = null,
    bool LegacyPrinters = false);

public static class InventoryCsv
{
    public const int MaximumBytes = 512 * 1024;
    public const int MaximumRows = 500;
    private static readonly string[] Header = ["id", "module", "category", "name", "address", "location"];
    private static readonly string[] FullHeader = [.. Header, "serial_number", "room", "floor", "model", "department"];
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
        var windowsEncoding = false;
        try
        {
            csv = StrictUtf8.GetString(buffer, 0, length).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            windowsEncoding = true;
            csv = CodePagesEncodingProvider.Instance.GetEncoding(1252)!.GetString(buffer, 0, length);
        }

        using var parser = new TextFieldParser(new StringReader(csv)) { TrimWhiteSpace = false };
        parser.SetDelimiters(",");
        try
        {
            var header = parser.EndOfData ? [] : parser.ReadFields() ?? [];
            var legacy = IsLegacyHeader(header);
            if (windowsEncoding && !legacy)
            {
                return new([], "CsvEncoding");
            }
            var extended = FullHeader.SequenceEqual(header, StringComparer.OrdinalIgnoreCase);
            if (!legacy && !extended && !Header.SequenceEqual(header, StringComparer.OrdinalIgnoreCase))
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
                if (values.Length != header.Length)
                {
                    return new([], "CsvColumns", row);
                }

                var draft = legacy ? LegacyPrinter(values) : new InventoryDraft
                {
                    Id = values[0],
                    Module = values[1],
                    Category = values[2],
                    Name = UndoSpreadsheetEscape(values[3]),
                    Address = values[4],
                    Location = UndoSpreadsheetEscape(values[5]),
                    SerialNumber = extended ? UndoSpreadsheetEscape(values[6]) : null,
                    Room = extended ? UndoSpreadsheetEscape(values[7]) : null,
                    Floor = extended ? UndoSpreadsheetEscape(values[8]) : null,
                    Model = extended ? UndoSpreadsheetEscape(values[9]) : null,
                    Department = extended ? UndoSpreadsheetEscape(values[10]) : null
                };
                var error = InventoryValidation.Validate(draft, out var device);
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

            return devices.Count == 0 ? new([], "CsvEmpty") : new(devices, LegacyPrinters: legacy);
        }
        catch (MalformedLineException)
        {
            return new([], "CsvMalformed");
        }
    }

    private static string NormalizeHeader(string value) => string.Concat(value.Normalize(NormalizationForm.FormD)
        .Where(char.IsAsciiLetterOrDigit)).ToLowerInvariant();

    private static bool IsLegacyHeader(string[] header)
    {
        if (header.Length is not (5 or 6))
        {
            return false;
        }

        var columns = header.Select(NormalizeHeader).ToArray();
        return columns[0] == "ip" && columns[1] is "numerodeserie" or "nmerodesrie" &&
            columns[2] is "salaarea" or "salarea" && columns[3] == "andar" &&
            columns[4] == "modeloimpressora" && (columns.Length == 5 || columns[5] == "setor");
    }

    private static InventoryDraft LegacyPrinter(string[] values)
    {
        var model = values[4].Trim();
        return new()
        {
            Module = "printers",
            Category = "printer",
            Name = model.Length == 0 ? values[1] : model,
            Address = ProbeTarget.TryParse(values[0].Trim(), out var ip) ? ip.ToString() : "",
            SerialNumber = values[1],
            Room = values[2],
            Floor = values[3],
            Model = model,
            Department = values.Length == 6 ? values[5] : null
        };
    }

    public static async Task WriteAsync(Stream destination, IEnumerable<InventoryDevice> devices, CancellationToken cancellationToken = default)
    {
        await using var output = new StreamWriter(destination, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), leaveOpen: true)
        {
            NewLine = "\r\n"
        };
        await output.WriteLineAsync(string.Join(',', FullHeader).AsMemory(), cancellationToken);
        foreach (var device in devices)
        {
            string[] values = [device.Id, device.Module, device.Category, device.Name, device.Address, device.Location,
                device.SerialNumber, device.Room, device.Floor, device.Model, device.Department];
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
