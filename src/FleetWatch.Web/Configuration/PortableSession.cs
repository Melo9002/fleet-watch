using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FleetWatch.Web.Security;
using Microsoft.Data.Sqlite;

namespace FleetWatch.Web.Configuration;

internal sealed class PortableSession
{
    private static readonly string directory = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
    private readonly bool showBrowser;
    private readonly string name;
    private readonly NamedWaitHandleOptions scope = new() { CurrentUserOnly = true, CurrentSessionOnly = true };

    public PortableSession(bool showBrowser)
    {
        this.showBrowser = showBrowser;
        name = "FleetWatch-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(directory.ToUpperInvariant())));
    }

    public void Run(bool stop, Action<string[], PortableSession?> runServer)
    {
        try
        {
            if (!OperatingSystem.IsWindows() || directory.StartsWith(@"\\", StringComparison.Ordinal) ||
                new DriveInfo(Path.GetPathRoot(directory)!).DriveType == DriveType.Network)
            {
                Fail("LOCAL", "Run on a local Windows drive / Execute em uma unidade local do Windows.");
                return;
            }

            if (stop)
            {
                if (!EventWaitHandle.TryOpenExisting(name + "-stop", scope, out var signal))
                {
                    Environment.ExitCode = 10;
                    return;
                }
                using (signal)
                {
                    signal.Set();
                }
                for (var i = 0; i < 150; i++)
                {
                    if (!EventWaitHandle.TryOpenExisting(name, scope, out var running))
                    {
                        Console.WriteLine("Stopped / Encerrado.");
                        return;
                    }
                    running.Dispose();
                    Thread.Sleep(100);
                }
                Fail("WAIT", "Still stopping / Encerramento em andamento.");
                return;
            }

            using var open = new EventWaitHandle(false, EventResetMode.AutoReset, name, scope, out var first);
            if (!first)
            {
                open.Set();
                Console.WriteLine("Reopening dashboard / Reabrindo painel.");
                return;
            }

            using var shutdown = new EventWaitHandle(false, EventResetMode.AutoReset, name + "-stop", scope);
            var config = Path.Combine(directory, "deployment.local.json");
            if (!File.Exists(config))
            {
                Fail("CONFIG", "Missing / Ausente: data\\local\\deployment.local.json");
                return;
            }

            Console.WriteLine("FleetWatch Portable | Starting / Iniciando...");
            Open = open;
            Shutdown = shutdown;
            runServer(["--deployment-config", config, "--FleetWatch:LocalDashboard=true",
                "--FleetWatch:DataDirectory", directory, "--urls", "http://127.0.0.1:0"], this);
        }
        catch (UnauthorizedAccessException)
        {
            Fail("WRITE", "Choose a writable folder / Escolha uma pasta com permissao de escrita.");
        }
        catch (SqliteException ex)
        {
            Fail($"SQLITE-{ex.SqliteErrorCode}", "Check the database copy / Confira a copia do banco.");
        }
        catch (Exception ex)
        {
            Fail($"START-{ex.GetType().Name}-{ex.HResult}", "Check the package and configuration / Confira a pasta e a configuracao.");
        }
    }

    private EventWaitHandle Open { get; set; } = null!;
    private EventWaitHandle Shutdown { get; set; } = null!;

    public FileStream? Acquire(FleetWatchSettings settings)
    {
        for (var retry = 0; ; retry++)
        {
            try { return AdminCommands.LockDatabase(settings); }
            catch (IOException ex) when ((ex.HResult & 65535) is 32 or 33)
            {
                if (retry == 12)
                {
                    Fail("LOCK", "Another process owns this database. Close the previous copy on its PC. / Banco em uso. Encerre a copia anterior no PC de origem.");
                    return null;
                }
                Thread.Sleep(250);
            }
        }
    }

    private readonly Lazy<string?> community = new(ReadCommunity);

    public void Configure(WebApplicationBuilder builder)
    {
        if (builder.Configuration.GetSection("Kestrel:Endpoints").Exists())
        {
            throw new InvalidOperationException("Portable mode requires loopback only.");
        }
        builder.Services.AddSingleton<Func<string?>>(() => community.Value);
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
    }

    public void Serve(WebApplication app, bool demo)
    {
        if (!demo)
        {
            var value = community.Value;
            Console.WriteLine(value == null
                ? "SNMP unavailable. Check snmp.local.json / SNMP indisponivel. Confira snmp.local.json."
                : "SNMP configured / SNMP configurado.");
        }
        app.Start();
        var url = app.Urls.Single();
        Console.WriteLine("Keep this window open. Ctrl+C stops monitoring / Mantenha esta janela aberta. Ctrl+C para encerrar.");
        void Show()
        {
            Console.WriteLine($"FleetWatch: {url}");
            if (!showBrowser) return;
            try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                Console.WriteLine("Open the address above / Abra o endereco acima.");
            }
        }
        Show();
        WaitHandle[] signals = [Shutdown, app.Lifetime.ApplicationStopping.WaitHandle, Open];
        while (WaitHandle.WaitAny(signals) == 2) Show();
        app.Lifetime.StopApplication();
        app.WaitForShutdown();
    }

    private static string? ReadCommunity()
    {
        static bool Valid(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 256 && !value.Any(char.IsControl);
        var value = Environment.GetEnvironmentVariable("FLEETWATCH_SNMP_COMMUNITY");
        if (Valid(value)) return value;
        var secret = Path.Combine(directory, "snmp.secret");
        if (OperatingSystem.IsWindows() && File.Exists(secret))
        {
            try
            {
                var bytes = ProtectedData.Unprotect(Convert.FromHexString(File.ReadAllText(secret).Trim()), null, DataProtectionScope.CurrentUser);
                try { value = Encoding.Unicode.GetString(bytes); }
                finally { CryptographicOperations.ZeroMemory(bytes); }
                if (Valid(value)) return value;
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException or IOException or UnauthorizedAccessException)
            {
                // The Windows credential may belong to a different machine.
            }
        }

        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, "snmp.local.json")));
            if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("community", out var field) &&
                field.ValueKind == JsonValueKind.String && Valid(field.GetString())) return field.GetString();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Never print input or parser details containing a credential.
        }
        return null;
    }

    private static void Fail(string code, string message)
    {
        Console.Error.WriteLine($"[FW-{code}] {message}");
        Environment.ExitCode = 1;
    }
}
