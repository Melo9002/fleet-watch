using System.Globalization;
using System.Text.Json;
using FleetWatch.Core.Monitoring;
using Microsoft.Data.Sqlite;

namespace FleetWatch.Storage;

public sealed record ReplacementLogEntry(string DeviceId, DateTimeOffset At, bool Premature, string Supply,
    JsonElement? PreviousMetrics, JsonElement? CurrentMetrics);

public sealed class MonitoringStore(string databasePath)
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

    private static SqliteCommand Command(SqliteConnection connection, SqliteTransaction? transaction,
        string sql, params (string Key, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (key, value) in parameters)
        {
            command.Parameters.AddWithValue(key, value ?? DBNull.Value);
        }

        return command;
    }

    public void Migrate()
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var metadata = Command(connection, transaction, """
            CREATE TABLE IF NOT EXISTS fw_migrations (version INTEGER PRIMARY KEY) STRICT;
            SELECT COALESCE(MAX(version), 0) FROM fw_migrations;
            """);
        var version = Convert.ToInt32(metadata.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (version > 2)
        {
            throw new InvalidDataException("The monitoring database uses a newer schema.");
        }

        if (version == 0)
        {
            using var migration = Command(connection, transaction, """
                CREATE TABLE fw_attempts (
                    id INTEGER PRIMARY KEY, device_id TEXT NOT NULL, at_ms INTEGER NOT NULL,
                    outcome INTEGER NOT NULL, condition INTEGER NOT NULL, reason TEXT,
                    latency INTEGER, metrics TEXT
                ) STRICT;
                CREATE INDEX fw_attempts_device ON fw_attempts(device_id, at_ms DESC, id DESC);
                CREATE INDEX fw_attempts_success ON fw_attempts(device_id, at_ms DESC, id DESC) WHERE outcome = 0;
                CREATE TABLE fw_collectors (
                    module TEXT PRIMARY KEY, started_ms INTEGER NOT NULL, finished_ms INTEGER,
                    succeeded INTEGER, unsuccessful INTEGER, failure TEXT, synthetic INTEGER NOT NULL
                ) STRICT;
                CREATE TABLE fw_events (
                    id INTEGER PRIMARY KEY, device_id TEXT NOT NULL, at_ms INTEGER NOT NULL,
                    kind TEXT NOT NULL, detail TEXT, certainty INTEGER NOT NULL
                ) STRICT;
                CREATE INDEX fw_events_device ON fw_events(device_id, at_ms DESC, id DESC);
                CREATE TABLE fw_alerts (
                    id INTEGER PRIMARY KEY, device_id TEXT NOT NULL, opened_ms INTEGER NOT NULL,
                    recovered_ms INTEGER, condition INTEGER NOT NULL, reason TEXT
                ) STRICT;
                CREATE UNIQUE INDEX fw_alerts_open ON fw_alerts(device_id) WHERE recovered_ms IS NULL;
                INSERT INTO fw_migrations VALUES (1);
                """);
            migration.ExecuteNonQuery();
        }

        if (version < 2)
        {
            using var upgrade = Command(connection, transaction, """
                ALTER TABLE fw_collectors ADD COLUMN last_completed_ms INTEGER;
                UPDATE fw_collectors SET last_completed_ms=finished_ms WHERE failure IS NULL;
                INSERT INTO fw_migrations VALUES (2);
                """);
            upgrade.ExecuteNonQuery();
        }

        transaction.Commit();
    }

    public void Record(string deviceId, DateTimeOffset at, ProbeResult result,
        Func<ProbeResult, ProbeResult, IEnumerable<string>>? suspectedReplacements = null, InventoryDevice? source = null,
        Func<ProbeResult, ProbeResult, IEnumerable<string>>? acceptableReplacements = null)
    {
        if (result.Outcome != AttemptOutcome.Observed)
        {
            // Keep independently observed reachability on the attempt; never promote it to a successful device reading.
            result = result with { Condition = DeviceCondition.Unknown };
        }

        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        if (source is not null)
        {
            using var stillCurrent = Command(connection, transaction, """
                SELECT 1 FROM devices WHERE id=$id AND address=$address AND module=$module AND category=$category
                """, ("$id", deviceId), ("$address", source.Address), ("$module", source.Module), ("$category", source.Category));
            if (stillCurrent.ExecuteScalar() is null)
            {
                return;
            }
        }
        var previous = GetLatest(connection, transaction, deviceId, onlyObserved: false);
        if (previous is not null && previous.At > at)
        {
            throw new ArgumentOutOfRangeException(nameof(at), "Collection attempts must be chronological.");
        }

        var lastObservation = result.Outcome == AttemptOutcome.Observed
            ? GetLatest(connection, transaction, deviceId, onlyObserved: true)
            : null;
        using var insert = Command(connection, transaction, """
            INSERT INTO fw_attempts(device_id, at_ms, outcome, condition, reason, latency, metrics)
            VALUES ($id, $at, $outcome, $condition, $reason, $latency, $metrics)
            """, ("$id", deviceId), ("$at", at.ToUnixTimeMilliseconds()), ("$outcome", (int)result.Outcome),
            ("$condition", (int)result.Condition), ("$reason", result.Reason),
            ("$latency", result.LatencyMs), ("$metrics", result.Metrics?.GetRawText()));
        insert.ExecuteNonQuery();

        if (previous is null || previous.Result.Outcome != result.Outcome)
        {
            if (result.Outcome != AttemptOutcome.Observed)
            {
                AddEvent(connection, transaction, deviceId, at, "AttemptFailed", result.Reason, EventCertainty.Confirmed);
            }
            else if (previous is not null)
            {
                AddEvent(connection, transaction, deviceId, at, "CollectionRecovered", null, EventCertainty.Confirmed);
            }
        }

        if (result.Outcome == AttemptOutcome.Observed)
        {
            UpdateAlerts(connection, transaction, deviceId, at, result, lastObservation?.Result);
            if (previous?.Result.Outcome == AttemptOutcome.Observed)
            {
                foreach (var supply in (suspectedReplacements?.Invoke(previous.Result, result) ?? []).Distinct(StringComparer.Ordinal))
                {
                    AddEvent(connection, transaction, deviceId, at, "SuspectedReplacement", supply, EventCertainty.Suspected);
                }
                foreach (var supply in (acceptableReplacements?.Invoke(previous.Result, result) ?? []).Distinct(StringComparer.Ordinal))
                {
                    AddEvent(connection, transaction, deviceId, at, "AcceptableReplacement", supply, EventCertainty.Suspected);
                }
            }
        }

        transaction.Commit();
    }

    private static void UpdateAlerts(SqliteConnection connection, SqliteTransaction transaction, string deviceId,
        DateTimeOffset at, ProbeResult result, ProbeResult? previous)
    {
        if (result.Condition == DeviceCondition.Unknown)
        {
            return;
        }

        if (result.Condition == DeviceCondition.Healthy)
        {
            using var close = Command(connection, transaction, """
                UPDATE fw_alerts SET recovered_ms=$at WHERE device_id=$id AND recovered_ms IS NULL
                """, ("$at", at.ToUnixTimeMilliseconds()), ("$id", deviceId));
            if (close.ExecuteNonQuery() > 0)
            {
                AddEvent(connection, transaction, deviceId, at, "DeviceRecovered", null, EventCertainty.Confirmed);
            }

            return;
        }

        if (result.Condition is DeviceCondition.Attention or DeviceCondition.Failed)
        {
            using var open = Command(connection, transaction, """
                INSERT INTO fw_alerts(device_id, opened_ms, condition, reason) VALUES ($id, $at, $condition, $reason)
                ON CONFLICT(device_id) WHERE recovered_ms IS NULL DO UPDATE SET condition=excluded.condition, reason=excluded.reason
                """, ("$id", deviceId), ("$at", at.ToUnixTimeMilliseconds()),
                ("$condition", (int)result.Condition), ("$reason", result.Reason));
            open.ExecuteNonQuery();
            if (previous?.Condition != result.Condition || previous.Reason != result.Reason)
            {
                AddEvent(connection, transaction, deviceId, at, "AttentionObserved", result.Reason, EventCertainty.Confirmed);
            }
        }
    }

    private static void AddEvent(SqliteConnection connection, SqliteTransaction transaction, string deviceId,
        DateTimeOffset at, string kind, string? detail, EventCertainty certainty)
    {
        using var command = Command(connection, transaction, """
            INSERT INTO fw_events(device_id,at_ms,kind,detail,certainty) VALUES($id,$at,$kind,$detail,$certainty)
            """, ("$id", deviceId), ("$at", at.ToUnixTimeMilliseconds()), ("$kind", kind),
            ("$detail", detail), ("$certainty", (int)certainty));
        command.ExecuteNonQuery();
    }

    private const string AttemptColumns = "id, device_id, at_ms, outcome, condition, reason, latency, metrics";

    private static StoredAttempt? GetLatest(SqliteConnection connection, SqliteTransaction? transaction,
        string id, bool onlyObserved)
    {
        var where = onlyObserved ? "AND outcome = 0" : "";
        using var command = Command(connection, transaction, $"""
            SELECT {AttemptColumns} FROM fw_attempts WHERE device_id=$id {where}
            ORDER BY at_ms DESC, id DESC LIMIT 1
            """, ("$id", id));
        using var row = command.ExecuteReader();
        return row.Read() ? ReadAttempt(row) : null;
    }

    private static string? StringOrNull(SqliteDataReader row, int index) => row.IsDBNull(index) ? null : row.GetString(index);

    private static StoredAttempt ReadAttempt(SqliteDataReader row)
    {
        JsonElement? metrics = null;
        if (!row.IsDBNull(7))
        {
            using var document = JsonDocument.Parse(row.GetString(7));
            metrics = document.RootElement.Clone();
        }

        return new(row.GetInt64(0), row.GetString(1), At(row, 2),
            new((AttemptOutcome)row.GetInt32(3), (DeviceCondition)row.GetInt32(4), StringOrNull(row, 5),
                row.IsDBNull(6) ? null : row.GetInt32(6), metrics));
    }

    private static DateTimeOffset At(SqliteDataReader row, int index) => DateTimeOffset.FromUnixTimeMilliseconds(row.GetInt64(index));

    public IReadOnlyDictionary<string, DeviceSnapshot> ReadSnapshots(IEnumerable<string> ids)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction(deferred: true);
        return ids.ToDictionary(id => id, id => new DeviceSnapshot(
            GetLatest(connection, transaction, id, onlyObserved: false),
            GetLatest(connection, transaction, id, onlyObserved: true)), StringComparer.Ordinal);
    }

    public IReadOnlyList<StoredAttempt> ReadHistory(string id, int count = 100)
    {
        using var connection = Open();
        using var command = Command(connection, null, $"""
            SELECT {AttemptColumns} FROM fw_attempts WHERE device_id=$id ORDER BY at_ms DESC,id DESC LIMIT $count
            """, ("$id", id), ("$count", Math.Clamp(count, 1, 500)));
        using var reader = command.ExecuteReader();
        var result = new List<StoredAttempt>();
        while (reader.Read())
        {
            result.Add(ReadAttempt(reader));
        }

        return result;
    }

    public IReadOnlyList<DeviceEvent> ReadEvents(string? id = null, int count = 100)
    {
        using var connection = Open();
        using var command = Command(connection, null, """
            SELECT id,device_id,kind,detail,at_ms,certainty FROM fw_events
            WHERE ($id IS NULL OR device_id=$id) ORDER BY at_ms DESC,id DESC LIMIT $count
            """, ("$id", id), ("$count", Math.Clamp(count, 1, 500)));
        using var reader = command.ExecuteReader();
        var result = new List<DeviceEvent>();
        while (reader.Read())
        {
            result.Add(new(reader.GetInt64(0), reader.GetString(1), reader.GetString(2),
                StringOrNull(reader, 3), At(reader, 4), (EventCertainty)reader.GetInt32(5)));
        }

        return result;
    }

    public IReadOnlyList<ReplacementLogEntry> ReadReplacementLog()
    {
        using var connection = Open();
        using var command = Command(connection, null, """
            SELECT e.device_id, e.at_ms, e.kind, e.detail, b.metrics, a.metrics
            FROM fw_events e
            LEFT JOIN fw_attempts a ON a.id = (
                SELECT id FROM fw_attempts WHERE device_id=e.device_id AND at_ms=e.at_ms AND outcome=0
                ORDER BY id DESC LIMIT 1)
            LEFT JOIN fw_attempts b ON b.id = (
                SELECT id FROM fw_attempts WHERE device_id=e.device_id AND
                    (at_ms < a.at_ms OR (at_ms=a.at_ms AND id < a.id))
                ORDER BY at_ms DESC, id DESC LIMIT 1)
            WHERE e.kind IN ('SuspectedReplacement', 'AcceptableReplacement') AND e.detail IS NOT NULL
            ORDER BY e.at_ms DESC, e.id DESC LIMIT 200
            """);
        using var reader = command.ExecuteReader();
        var entries = new List<ReplacementLogEntry>();
        while (reader.Read())
        {
            entries.Add(new(reader.GetString(0), At(reader, 1), reader.GetString(2) == "SuspectedReplacement",
                reader.GetString(3), ReadMetrics(reader, 4), ReadMetrics(reader, 5)));
        }
        return entries;
    }

    private static JsonElement? ReadMetrics(SqliteDataReader reader, int index)
    {
        if (reader.IsDBNull(index))
        {
            return null;
        }
        using var document = JsonDocument.Parse(reader.GetString(index));
        return document.RootElement.Clone();
    }

    public IReadOnlySet<string> ReadSuspectedReplacementDevices(DateTimeOffset since)
    {
        using var connection = Open();
        using var command = Command(connection, null, """
            SELECT DISTINCT device_id FROM fw_events
            WHERE kind='SuspectedReplacement' AND at_ms >= $since
            """, ("$since", since.ToUnixTimeMilliseconds()));
        using var reader = command.ExecuteReader();
        var devices = new HashSet<string>(StringComparer.Ordinal);
        while (reader.Read())
        {
            devices.Add(reader.GetString(0));
        }
        return devices;
    }

    public IReadOnlyList<OperationalAlert> ReadAlerts()
    {
        using var connection = Open();
        using var command = Command(connection, null, """
            SELECT device_id,opened_ms,recovered_ms,condition,reason FROM fw_alerts
            ORDER BY recovered_ms IS NOT NULL, opened_ms DESC LIMIT 300
            """);
        using var reader = command.ExecuteReader();
        var result = new List<OperationalAlert>();
        while (reader.Read())
        {
            result.Add(new(reader.GetString(0), At(reader, 1), reader.IsDBNull(2) ? null : At(reader, 2),
                (DeviceCondition)reader.GetInt32(3), StringOrNull(reader, 4)));
        }

        return result;
    }

    public void WriteCollector(CollectorRun run)
    {
        using var connection = Open();
        using var command = Command(connection, null, """
            INSERT INTO fw_collectors VALUES ($module,$start,$finish,$ok,$failed,$failure,$demo,$lastCompleted)
            ON CONFLICT(module) DO UPDATE SET started_ms=excluded.started_ms, finished_ms=excluded.finished_ms,
            succeeded=excluded.succeeded, unsuccessful=excluded.unsuccessful, failure=excluded.failure, synthetic=excluded.synthetic,
            last_completed_ms=COALESCE(excluded.last_completed_ms, fw_collectors.last_completed_ms)
            """, ("$module", run.Module), ("$start", run.StartedAt.ToUnixTimeMilliseconds()),
            ("$finish", run.FinishedAt?.ToUnixTimeMilliseconds()), ("$ok", run.Successful),
            ("$failed", run.Unsuccessful), ("$failure", run.Failure), ("$demo", run.Synthetic ? 1 : 0),
            ("$lastCompleted", run.Failure is null ? run.FinishedAt?.ToUnixTimeMilliseconds() : null));
        command.ExecuteNonQuery();
    }

    public IReadOnlyList<CollectorRun> ReadCollectors()
    {
        using var connection = Open();
        using var command = Command(connection, null, "SELECT * FROM fw_collectors ORDER BY module");
        using var reader = command.ExecuteReader();
        var runs = new List<CollectorRun>();
        while (reader.Read())
        {
            runs.Add(new(reader.GetString(0), At(reader, 1), reader.IsDBNull(2) ? null : At(reader, 2),
                reader.IsDBNull(3) ? null : reader.GetInt32(3), reader.IsDBNull(4) ? null : reader.GetInt32(4),
                StringOrNull(reader, 5), reader.GetInt32(6) == 1, reader.IsDBNull(7) ? null : At(reader, 7)));
        }

        return runs;
    }

    public void PurgeBefore(DateTimeOffset cutoff)
    {
        using var connection = Open();
        using var transaction = connection.BeginTransaction();
        using var command = Command(connection, transaction, """
            DELETE FROM fw_attempts AS old
                WHERE old.at_ms < $cutoff
                AND old.id IS NOT (SELECT id FROM fw_attempts WHERE device_id=old.device_id ORDER BY at_ms DESC,id DESC LIMIT 1)
                AND old.id IS NOT (SELECT id FROM fw_attempts WHERE device_id=old.device_id AND outcome=0 ORDER BY at_ms DESC,id DESC LIMIT 1);
            DELETE FROM fw_events WHERE at_ms < $cutoff;
            DELETE FROM fw_alerts WHERE recovered_ms < $cutoff;
            """, ("$cutoff", cutoff.ToUnixTimeMilliseconds()));
        command.ExecuteNonQuery();
        transaction.Commit();
    }
}
