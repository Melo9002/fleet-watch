using FleetWatch.Core.Monitoring;
using Microsoft.Data.Sqlite;

namespace FleetWatch.Storage;

public sealed class SqliteInventory(string databasePath)
{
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
        command.CommandText = """
            INSERT INTO devices
            SELECT $id, $module, $category, $name, $address, $location
            WHERE NOT EXISTS (SELECT 1 FROM retired_device_ids WHERE id=$id)
            ON CONFLICT (id) DO NOTHING;
            """;
        foreach (var field in new[] { "$id", "$module", "$category", "$name", "$address", "$location" })
        {
            command.Parameters.Add(field, SqliteType.Text);
        }

        foreach (var device in seed)
        {
            command.Parameters["$id"].Value = device.Id;
            command.Parameters["$module"].Value = device.Module;
            command.Parameters["$category"].Value = device.Category;
            command.Parameters["$name"].Value = device.Name;
            command.Parameters["$address"].Value = device.Address;
            command.Parameters["$location"].Value = device.Location;
            command.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public IReadOnlyList<InventoryDevice> ReadAll() => ReadRows().ToArray();

    public IEnumerable<InventoryDevice> ReadRows()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, module, category, name, address, location FROM devices ORDER BY module, name, id;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            yield return new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetString(4), reader.GetString(5));
        }
    }

    public bool InsertAll(IEnumerable<InventoryDevice> devices)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = """
            INSERT INTO devices (id, module, category, name, address, location)
            SELECT $id, $module, $category, $name, $address, $location
            WHERE NOT EXISTS (SELECT 1 FROM retired_device_ids WHERE id=$id)
            ON CONFLICT (id) DO NOTHING;
            """;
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

    public bool Update(InventoryDevice device)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            UPDATE devices SET name=$name, location=$location
            WHERE id=$id AND module=$module AND category=$category AND address=$address;
            """;
        BindDevice(command, device);
        return command.ExecuteNonQuery() == 1;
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
    }
}
