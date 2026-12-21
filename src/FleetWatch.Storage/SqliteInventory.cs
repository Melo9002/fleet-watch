using FleetWatch.Core.Monitoring;
using Microsoft.Data.Sqlite;

namespace FleetWatch.Storage;

public sealed record PrinterImportResult(int Added, int Updated, int Unchanged, int Conflicts);

public sealed class SqliteInventory(string databasePath)
{
    private static readonly string[] IdentificationColumns = ["serial_number", "room", "floor", "model", "department"];
    private const string InsertDevice = """
        INSERT INTO devices (id, module, category, name, address, location, serial_number, room, floor, model, department)
        SELECT $id, $module, $category, $name, $address, $location, $serial, $room, $floor, $model, $department
        WHERE NOT EXISTS (SELECT 1 FROM retired_device_ids WHERE id=$id)
        ON CONFLICT (id) DO NOTHING;
        """;
    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Pooling = false
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    public void Initialize(IEnumerable<InventoryDevice> seed)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS devices (
                id TEXT PRIMARY KEY, module TEXT NOT NULL, category TEXT NOT NULL,
                name TEXT NOT NULL, address TEXT NOT NULL, location TEXT NOT NULL
            ) STRICT;
            CREATE TABLE IF NOT EXISTS retired_device_ids (id TEXT PRIMARY KEY) STRICT;
            CREATE TRIGGER IF NOT EXISTS retire_deleted_device AFTER DELETE ON devices
            BEGIN
                INSERT OR IGNORE INTO retired_device_ids VALUES (old.id);
            END;
            """;
        command.ExecuteNonQuery();
        command.CommandText = "PRAGMA table_info(devices);";
        var columns = new HashSet<string>(StringComparer.Ordinal);
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                columns.Add(reader.GetString(1));
            }
        }
        foreach (var column in IdentificationColumns.Where(column => !columns.Contains(column)))
        {
            command.CommandText = $"ALTER TABLE devices ADD COLUMN {column} TEXT NOT NULL DEFAULT '';";
            command.ExecuteNonQuery();
        }
        command.CommandText = InsertDevice;
        foreach (var device in seed)
        {
            BindDevice(command, device);
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public IReadOnlyList<InventoryDevice> ReadAll() => ReadRows().ToArray();

    public IEnumerable<InventoryDevice> ReadRows()
    {
        using var connection = Open();
        foreach (var device in ReadRows(connection, null))
        {
            yield return device;
        }
    }

    private static IEnumerable<InventoryDevice> ReadRows(SqliteConnection connection, SqliteTransaction? transaction)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            SELECT id, module, category, name, address, location, serial_number, room, floor, model, department
            FROM devices ORDER BY module, name, id;
            """;
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            yield return new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetString(4), reader.GetString(5))
            {
                SerialNumber = reader.GetString(6),
                Room = reader.GetString(7),
                Floor = reader.GetString(8),
                Model = reader.GetString(9),
                Department = reader.GetString(10)
            };
        }
    }

    public bool InsertAll(IEnumerable<InventoryDevice> devices)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = InsertDevice;
        foreach (var device in devices)
        {
            BindDevice(command, device);
            if (command.ExecuteNonQuery() != 1)
            {
                return false;
            }
        }

        transaction.Commit();
        return true;
    }

    public int InsertNewPrinters(IEnumerable<InventoryDevice> devices)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO devices (id, module, category, name, address, location, serial_number, room, floor, model, department)
            SELECT $id, $module, $category, $name, $address, $location, $serial, $room, $floor, $model, $department
            WHERE NOT EXISTS (SELECT 1 FROM retired_device_ids WHERE id=$id)
              AND NOT EXISTS (
                  SELECT 1 FROM devices WHERE module='printers' AND
                    (($address<>'' AND address=$address) OR ($serial<>'' AND serial_number=$serial COLLATE NOCASE))
              )
            ON CONFLICT (id) DO NOTHING;
            """;
        var inserted = 0;
        foreach (var device in devices)
        {
            BindDevice(command, device);
            inserted += command.ExecuteNonQuery();
        }
        transaction.Commit();
        return inserted;
    }

    public bool Update(InventoryDevice device)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE devices SET name=$name, location=$location, address=$address, serial_number=$serial,
              room=$room, floor=$floor, model=$model, department=$department
            WHERE id=$id AND module=$module AND category=$category
              AND (address=$address OR (module='printers' AND address=''));
            """;
        BindDevice(command, device);
        return command.ExecuteNonQuery() == 1;
    }

    public PrinterImportResult MergePrintersBySerial(IReadOnlyList<InventoryDevice> devices)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        var existing = ReadRows(connection, transaction).Where(device => device.Module == "printers").ToArray();
        var bySerial = existing.Where(device => device.SerialNumber.Length > 0)
            .ToLookup(device => device.SerialNumber, StringComparer.OrdinalIgnoreCase);
        var byAddress = existing.Where(device => device.Address.Length > 0)
            .ToLookup(device => device.Address, StringComparer.Ordinal);
        var incomingSerials = devices.Where(device => device.SerialNumber.Length > 0)
            .ToLookup(device => device.SerialNumber, StringComparer.OrdinalIgnoreCase);
        var incomingAddresses = devices.Where(device => device.Address.Length > 0)
            .ToLookup(device => device.Address, StringComparer.Ordinal);

        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = InsertDevice;
        using var update = connection.CreateCommand();
        update.Transaction = transaction;
        update.CommandText = """
            UPDATE devices SET address=$address, location=$location, room=$room, floor=$floor,
              model=$model, department=$department WHERE id=$id;
            """;
        var added = 0;
        var updated = 0;
        var unchanged = 0;
        var conflicts = 0;
        foreach (var device in devices)
        {
            var matches = bySerial[device.SerialNumber];
            if (device.Module != "printers" || matches.Count() > 1 ||
                incomingSerials[device.SerialNumber].Count() > 1 || incomingAddresses[device.Address].Count() > 1)
            {
                conflicts++;
                continue;
            }

            var prior = matches.SingleOrDefault();
            if (byAddress[device.Address].Any(owner => owner.Id != prior?.Id))
            {
                conflicts++;
                continue;
            }

            if (prior is null)
            {
                BindDevice(insert, device);
                if (insert.ExecuteNonQuery() == 1)
                {
                    added++;
                }
                else
                {
                    conflicts++;
                }
                continue;
            }

            var merged = prior with
            {
                Address = PreferSupplied(device.Address, prior.Address),
                Location = PreferSupplied(device.Location, prior.Location),
                Room = PreferSupplied(device.Room, prior.Room),
                Floor = PreferSupplied(device.Floor, prior.Floor),
                Model = PreferSupplied(device.Model, prior.Model),
                Department = PreferSupplied(device.Department, prior.Department)
            };
            if (merged == prior)
            {
                unchanged++;
                continue;
            }

            BindDevice(update, merged);
            update.ExecuteNonQuery();
            updated++;
        }
        transaction.Commit();
        return new(added, updated, unchanged, conflicts);
    }

    private static string PreferSupplied(string supplied, string existing) => supplied.Length == 0 ? existing : supplied;

    public static string PrinterSnapshot(IEnumerable<InventoryDevice> devices)
    {
        var printers = devices.Where(device => device.Module == "printers").OrderBy(device => device.Id, StringComparer.Ordinal);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(printers)));
    }

    public int DeletePrinters(string snapshot)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        if (PrinterSnapshot(ReadRows(connection, transaction)) != snapshot)
        {
            return 0;
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = "DELETE FROM devices WHERE module='printers';";
        var count = command.ExecuteNonQuery();
        transaction.Commit();
        return count;
    }

    public bool Delete(string id)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM devices WHERE id=$id;";
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteNonQuery() == 1;
    }

    private static void BindDevice(SqliteCommand command, InventoryDevice device)
    {
        command.Parameters.Clear();
        command.Parameters.AddWithValue("$id", device.Id);
        command.Parameters.AddWithValue("$module", device.Module);
        command.Parameters.AddWithValue("$category", device.Category);
        command.Parameters.AddWithValue("$name", device.Name);
        command.Parameters.AddWithValue("$address", device.Address);
        command.Parameters.AddWithValue("$location", device.Location);
        command.Parameters.AddWithValue("$serial", device.SerialNumber);
        command.Parameters.AddWithValue("$room", device.Room);
        command.Parameters.AddWithValue("$floor", device.Floor);
        command.Parameters.AddWithValue("$model", device.Model);
        command.Parameters.AddWithValue("$department", device.Department);
    }
}
