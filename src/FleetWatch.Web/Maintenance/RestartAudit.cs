using Microsoft.Data.Sqlite;

namespace FleetWatch.Web.Maintenance;

public sealed class RestartAudit(string databasePath)
{
    public bool TryRequest(RestartOperation operation, TimeSpan cooldown)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = """
            INSERT INTO maintenance_requests (id, device_id, device_name, actor, mode, status, requested_at, updated_at)
            SELECT $id, $device, $name, $actor, $mode, $status, $now, $now
            WHERE NOT EXISTS (
                SELECT 1 FROM maintenance_requests
                WHERE device_id = $device AND (status IN ('Requested', 'OutcomeUnknown') OR requested_at >= $cutoff)
            )
            ON CONFLICT(id) DO NOTHING;
            """;
        insert.Parameters.AddWithValue("$id", operation.Id.ToString("N"));
        insert.Parameters.AddWithValue("$device", operation.DeviceId);
        insert.Parameters.AddWithValue("$name", operation.DeviceName);
        insert.Parameters.AddWithValue("$actor", operation.Actor);
        insert.Parameters.AddWithValue("$mode", operation.Mode.ToString());
        insert.Parameters.AddWithValue("$status", RestartStatus.Requested.ToString());
        insert.Parameters.AddWithValue("$now", operation.RequestedAt.ToUnixTimeMilliseconds());
        insert.Parameters.AddWithValue("$cutoff", operation.RequestedAt.Subtract(cooldown).ToUnixTimeMilliseconds());
        if (insert.ExecuteNonQuery() != 1)
        {
            return false;
        }

        AddEvent(connection, transaction, operation.Id, RestartStatus.Requested, operation.RequestedAt);
        transaction.Commit();
        return true;
    }

    public void Transition(Guid id, RestartStatus from, RestartStatus to, DateTimeOffset at)
    {
        if ((from == RestartStatus.Requested && to is RestartStatus.Executed or RestartStatus.Failed or RestartStatus.OutcomeUnknown) ||
            (from == RestartStatus.Executed && to == RestartStatus.Verified))
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();
            using var update = connection.CreateCommand();
            update.Transaction = transaction;
            update.CommandText = """
                UPDATE maintenance_requests SET status = $to, updated_at = MAX(updated_at, $at)
                WHERE id = $id AND status = $from;
                """;
            update.Parameters.AddWithValue("$to", to.ToString());
            update.Parameters.AddWithValue("$from", from.ToString());
            update.Parameters.AddWithValue("$at", at.ToUnixTimeMilliseconds());
            update.Parameters.AddWithValue("$id", id.ToString("N"));
            if (update.ExecuteNonQuery() != 1)
            {
                throw new InvalidOperationException("Invalid persisted maintenance state.");
            }

            AddEvent(connection, transaction, id, to, at);
            transaction.Commit();
            return;
        }

        throw new InvalidOperationException("Invalid maintenance transition.");
    }

    public IReadOnlyList<RestartOperation> ReadRecent()
    {
        using var connection = Open();
        using var query = connection.CreateCommand();
        query.CommandText = """
            SELECT id, device_id, device_name, actor, mode, status, requested_at, updated_at
            FROM maintenance_requests ORDER BY requested_at DESC, id LIMIT 50;
            """;
        using var reader = query.ExecuteReader();
        var operations = new List<RestartOperation>();
        while (reader.Read())
        {
            operations.Add(new(Guid.ParseExact(reader.GetString(0), "N"), reader.GetString(1), reader.GetString(2),
                reader.GetString(3), Enum.Parse<RestartMode>(reader.GetString(4)),
                Enum.Parse<RestartStatus>(reader.GetString(5)),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6)),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(7))));
        }

        return operations;
    }

    public IReadOnlyList<RestartAuditEvent> ReadEvents(Guid id)
    {
        using var connection = Open();
        using var query = connection.CreateCommand();
        query.CommandText = """
            SELECT status, at FROM maintenance_events WHERE request_id = $id ORDER BY event_seq;
            """;
        query.Parameters.AddWithValue("$id", id.ToString("N"));
        using var reader = query.ExecuteReader();
        var events = new List<RestartAuditEvent>();
        while (reader.Read())
        {
            events.Add(new(Enum.Parse<RestartStatus>(reader.GetString(0)),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(1))));
        }

        return events;
    }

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
            using var schema = connection.CreateCommand();
            schema.CommandText = """
                PRAGMA foreign_keys = ON;
                CREATE TABLE IF NOT EXISTS maintenance_requests (
                    id TEXT PRIMARY KEY, device_id TEXT NOT NULL, device_name TEXT NOT NULL, actor TEXT NOT NULL,
                    mode TEXT NOT NULL, status TEXT NOT NULL, requested_at INTEGER NOT NULL, updated_at INTEGER NOT NULL
                ) STRICT;
                CREATE INDEX IF NOT EXISTS ix_maintenance_target_time ON maintenance_requests (device_id, requested_at);
                CREATE TABLE IF NOT EXISTS maintenance_events (
                    event_seq INTEGER PRIMARY KEY, request_id TEXT NOT NULL REFERENCES maintenance_requests(id),
                    status TEXT NOT NULL, at INTEGER NOT NULL
                ) STRICT;
                CREATE INDEX IF NOT EXISTS ix_maintenance_events_request ON maintenance_events (request_id);
                """;
            schema.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void AddEvent(SqliteConnection connection, SqliteTransaction transaction, Guid id,
        RestartStatus status, DateTimeOffset at)
    {
        using var insert = connection.CreateCommand();
        insert.Transaction = transaction;
        insert.CommandText = "INSERT INTO maintenance_events (request_id, status, at) VALUES ($id, $status, $at);";
        insert.Parameters.AddWithValue("$id", id.ToString("N"));
        insert.Parameters.AddWithValue("$status", status.ToString());
        insert.Parameters.AddWithValue("$at", at.ToUnixTimeMilliseconds());
        insert.ExecuteNonQuery();
    }
}
