using System.Text;
using FleetWatch.Core.Monitoring;
using FleetWatch.Storage;
using FleetWatch.Web.Inventory;

namespace FleetWatch.Tests;

public sealed class InventoryTests
{
    private const string Header = "id,module,category,name,address,location";

    [Theory]
    [InlineData(" 192.0.2.3 ", "192.0.2.3")]
    [InlineData("192.0.2.1", "192.0.2.1")]
    [InlineData("2001:db8:0::2", "2001:db8::2")]
    public void ValidationNormalizesOneAddress(string supplied, string expected)
    {
        var draft = new InventoryDraft { Module = "Totems", Category = "display-panel", Name = " Demo ", Address = supplied };
        Assert.Null(InventoryValidation.Validate(draft, out var device));
        Assert.NotNull(device);
        Assert.Equal(expected, device.Address);
        Assert.Equal("Demo", device.Name);
        Assert.Equal("totems", device.Module);
    }

    [Theory]
    [InlineData("192.0.2.0/24")]
    [InlineData("192.0.2.1-192.0.2.9")]
    [InlineData("https://demo.example")]
    [InlineData("*.example")]
    [InlineData("demo.example")]
    [InlineData("192.0.2.01")]
    [InlineData("224.0.0.2")]
    [InlineData("0.0.0.0")]
    [InlineData("ff02::1")]
    [InlineData("fe80::2%3")]
    public void ValidationRejectsAmbiguousOrNonUnicastTargets(string supplied)
    {
        var draft = new InventoryDraft { Module = "printers", Category = "printer", Name = "Printer", Address = supplied };
        Assert.Equal("InvalidAddress", InventoryValidation.Validate(draft, out var device));
        Assert.Null(device);
    }

    [Fact]
    public async Task PrinterWithoutAddressCanBeImportedAndAssignedOneAddress()
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes($"{Header}\nalpha,printers,printer,Printer,,Example"));
        var result = await InventoryCsv.ReadAsync(stream);
        Assert.Null(result.Error);
        var printer = Assert.Single(result.Devices);
        Assert.Empty(printer.Address);

        using var folder = new TemporaryDirectory();
        var store = new SqliteInventory(folder.FilePath("inventory.db"));
        store.Initialize([]);
        Assert.True(store.InsertAll([printer]));
        var assigned = printer with { Address = "192.0.2.5" };
        Assert.True(store.Update(assigned));
        Assert.False(store.Update(printer));
        Assert.False(store.Update(printer with { Address = "192.0.2.6" }));
        Assert.Equal(assigned, Assert.Single(store.ReadAll()));
    }

    [Fact]
    public async Task CsvRoundTripsQuotedUnicodeAndNeutralizesSpreadsheetFormulas()
    {
        var device = new InventoryDevice("demo", "printers", "printer", "=SOMA(1,2)", "192.0.2.10", "'Ala, \"relógio\"")
        {
            SerialNumber = "DEMO100",
            Room = "Room 7",
            Floor = "2",
            Model = "Example Printer",
            Department = "Information Technology"
        };
        using var stream = new MemoryStream();
        await InventoryCsv.WriteAsync(stream, [device]);
        var content = stream.ToArray();
        Assert.Contains("\"'=SOMA(1,2)\"", Encoding.UTF8.GetString(content), StringComparison.Ordinal);
        Assert.Contains("\"''Ala, \"\"relógio\"\"\"", Encoding.UTF8.GetString(content), StringComparison.Ordinal);
        stream.Position = 0;
        var result = await InventoryCsv.ReadAsync(stream);
        Assert.Null(result.Error);
        Assert.Equal(device, Assert.Single(result.Devices));
    }

    [Fact]
    public async Task CsvRejectsTheWholeFileOnAnInvalidOrDuplicateRow()
    {
        var valid = "alpha,totems,clock,Clock,192.0.2.10,Example";
        using var invalid = new MemoryStream(Encoding.UTF8.GetBytes($"{Header}\n{valid}\nbeta,totems,clock,Bad,192.0.2.0/24,Example"));
        var invalidResult = await InventoryCsv.ReadAsync(invalid);
        Assert.Equal("InvalidAddress", invalidResult.Error);
        Assert.Equal(3, invalidResult.Row);
        Assert.Empty(invalidResult.Devices);

        using var duplicates = new MemoryStream(Encoding.UTF8.GetBytes($"{Header}\n{valid}\n{valid}"));
        var duplicateResult = await InventoryCsv.ReadAsync(duplicates);
        Assert.Equal("DuplicateId", duplicateResult.Error);
        Assert.Empty(duplicateResult.Devices);
    }

    [Fact]
    public async Task CsvEnforcesSizeRowAndEncodingLimits()
    {
        using var large = new MemoryStream(new byte[InventoryCsv.MaximumBytes + 1]);
        Assert.Equal("CsvSize", (await InventoryCsv.ReadAsync(large)).Error);
        using var invalidUtf8 = new MemoryStream([0xc0, 0x80]);
        Assert.Equal("CsvEncoding", (await InventoryCsv.ReadAsync(invalidUtf8)).Error);
        var rows = Enumerable.Range(1, InventoryCsv.MaximumRows + 1)
            .Select(index => $"demo-{index},printers,printer,Example,192.0.2.2,Room");
        using var many = new MemoryStream(Encoding.UTF8.GetBytes($"{Header}\n{string.Join('\n', rows)}"));
        Assert.Equal("CsvRows", (await InventoryCsv.ReadAsync(many)).Error);
    }

    [Fact]
    public void WriteOperationsPersistAndDuplicateImportRollsBackAllRows()
    {
        using var folder = new TemporaryDirectory();
        var path = folder.FilePath("inventory.db");
        var store = new SqliteInventory(path);
        var first = new InventoryDevice("alpha", "printers", "printer", "First", "192.0.2.1", "Example");
        var second = new InventoryDevice("beta", "totems", "clock", "Second", "192.0.2.10", "Example");
        store.Initialize([]);
        Assert.True(store.InsertAll([first]));
        Assert.False(store.InsertAll([second, first]));
        Assert.Equal(first, Assert.Single(new SqliteInventory(path).ReadAll()));

        var changed = first with { Name = "Renamed" };
        Assert.True(store.Update(changed));
        Assert.Equal(changed, Assert.Single(new SqliteInventory(path).ReadAll()));
        Assert.False(store.Update(second));
        Assert.False(store.Delete(second.Id));
        Assert.True(store.Delete(first.Id));
        Assert.Empty(new SqliteInventory(path).ReadAll());
    }
}
