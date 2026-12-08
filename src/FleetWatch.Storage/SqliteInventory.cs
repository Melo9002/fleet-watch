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
            """;
        command.ExecuteNonQuery();
        command.CommandText = """
            INSERT INTO devices VALUES ($id, $module, $category, $name, $address, $location)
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

    public IReadOnlyList<InventoryDevice> ReadAll()
    {
        using var connection = Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, module, category, name, address, location FROM devices ORDER BY module, name, id;";
        using var reader = command.ExecuteReader();
        var devices = new List<InventoryDevice>();
        while (reader.Read())
        {
            devices.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), reader.GetString(4), reader.GetString(5)));
        }

        return devices;
    }
}
