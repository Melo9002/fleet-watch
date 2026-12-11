using FleetWatch.Web.Configuration;
using Microsoft.Data.Sqlite;

namespace FleetWatch.Web.Security;

public static class AdminCommands
{
    public static FileStream LockDatabase(FleetWatchSettings settings) =>
        File.Open(settings.DatabasePath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);

    public static int Run(string[] args, IConfiguration configuration)
    {
        try
        {
            if (args[0] == "--hash-password" && args.Length == 1)
            {
                Console.Error.Write("Password (input hidden): ");
                var password = ReadPassword();
                Console.Error.WriteLine();
                if (password.Length is < 12 or > 256)
                {
                    throw new InvalidOperationException("Use a password with 12–256 characters.");
                }

                Console.WriteLine(OperatorAccounts.Hash(password));
                return 0;
            }

            if (args.Length != 2 || !Path.IsPathFullyQualified(args[1]))
            {
                throw new ArgumentException("Use --backup or --restore with an absolute SQLite file path.");
            }

            var settings = FleetWatchSettings.Read(configuration);
            Directory.CreateDirectory(settings.DataDirectory);
            using var instance = LockDatabase(settings);
            if (args[0] == "--backup")
            {
                Backup(settings.DatabasePath, args[1]);
            }
            else
            {
                Restore(args[1], settings.DatabasePath);
            }

            Console.WriteLine("Database operation completed.");
            return 0;
        }
        catch (Exception error) when (error is IOException or SqliteException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            Console.Error.WriteLine(error.Message);
            return 1;
        }
    }

    public static void Backup(string source, string destination)
    {
        if (!File.Exists(source))
        {
            throw new FileNotFoundException("There is no database to back up.");
        }

        using (File.Open(destination, FileMode.CreateNew))
        {
        }

        try
        {
            using var input = Open(source, SqliteOpenMode.ReadOnly);
            using var output = Open(destination, SqliteOpenMode.ReadWrite);
            input.BackupDatabase(output);
            Verify(output);
        }
        catch
        {
            File.Delete(destination);
            throw;
        }
    }

    public static void Restore(string source, string destination)
    {
        if (Path.GetFullPath(source).Equals(Path.GetFullPath(destination), StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Select a separate backup file.");
        }

        var staged = destination + ".restore-" + Guid.NewGuid().ToString("N");
        try
        {
            Backup(source, staged);
            if (File.Exists(destination))
            {
                Backup(destination, destination + ".pre-restore-" + Guid.NewGuid().ToString("N"));
            }

            File.Move(staged, destination, overwrite: true);
        }
        finally
        {
            File.Delete(staged);
        }
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = mode,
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

    private static void Verify(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check";
        if (!Equals(command.ExecuteScalar(), "ok"))
        {
            throw new InvalidDataException("SQLite integrity check failed.");
        }

        command.CommandText = "SELECT COUNT(*) FROM sqlite_schema WHERE type='table' AND name IN ('devices','fw_migrations')";
        if (!Equals(command.ExecuteScalar(), 2L))
        {
            throw new InvalidDataException("The backup is not a FleetWatch database.");
        }
    }

    private static string ReadPassword()
    {
        if (Console.IsInputRedirected)
        {
            return Console.ReadLine() ?? "";
        }

        var password = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
            {
                return password.ToString();
            }

            if (key.Key == ConsoleKey.Backspace && password.Length > 0)
            {
                password.Length--;
            }
            else if (!char.IsControl(key.KeyChar) && password.Length < 257)
            {
                password.Append(key.KeyChar);
            }
        }
    }
}
