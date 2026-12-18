using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using FleetWatch.Web.Collection;
using FleetWatch.Web.Collection.Protocols;

namespace FleetWatch.Web.Configuration;

public sealed record EditableSettings(string Revision, int PrinterInterval, int TotemInterval, int Timeout,
    int Concurrency, int Retention, int MaxAge, int Warning, int Critical, int PrematureReplacementAbove);

public sealed class DeploymentSettingsFile(string? path)
{
    private readonly Lock gate = new();

    public bool IsConfigured => !string.IsNullOrWhiteSpace(path);

    public EditableSettings Read()
    {
        lock (gate)
        {
            var (document, revision) = Load();
            var config = Bind(document);
            var monitor = MonitoringOptions.Read(config);
            var protocols = ProtocolProbeSettings.Read(config.GetSection("FleetWatch:Protocols"));
            var application = FleetWatchSettings.Read(config);
            return new(revision, monitor.PrinterIntervalSeconds, monitor.TotemIntervalSeconds, monitor.TimeoutSeconds,
                monitor.ConcurrencyPerModule, monitor.RetentionDays, application.StaleAfterSeconds,
                protocols.SupplyWarningPercent, protocols.SupplyCriticalPercent, monitor.PrematureReplacementAbove);
        }
    }

    public bool Save(EditableSettings edits)
    {
        lock (gate)
        {
            var (document, revision) = Load();
            if (revision != edits.Revision)
            {
                return false;
            }

            var fleet = Section(document, "FleetWatch");
            var monitoring = Section(fleet, "Monitoring");
            var protocols = Section(fleet, "Protocols");
            fleet["StaleAfterSeconds"] = edits.MaxAge;
            monitoring["PrinterIntervalSeconds"] = edits.PrinterInterval;
            monitoring["TotemIntervalSeconds"] = edits.TotemInterval;
            monitoring["TimeoutSeconds"] = edits.Timeout;
            monitoring["ConcurrencyPerModule"] = edits.Concurrency;
            monitoring["RetentionDays"] = edits.Retention;
            monitoring["PrematureReplacementAbove"] = edits.PrematureReplacementAbove;
            protocols["SupplyWarningPercent"] = edits.Warning;
            protocols["SupplyCriticalPercent"] = edits.Critical;
            var config = Bind(document);
            FleetWatchSettings.Read(config);
            MonitoringOptions.Read(config);
            ProtocolProbeSettings.Read(config.GetSection("FleetWatch:Protocols"));

            var file = path!;
            var pending = file + ".fleetwatch-" + Guid.NewGuid().ToString("N");
            try
            {
                var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
                if (!OperatingSystem.IsWindows())
                {
                    options.UnixCreateMode = File.GetUnixFileMode(file);
                }
                using (var output = new FileStream(pending, options))
                {
                    JsonSerializer.Serialize(output, document, new JsonSerializerOptions { WriteIndented = true });
                    output.Flush(flushToDisk: true);
                }
                File.Replace(pending, file, null);
            }
            finally
            {
                if (File.Exists(pending))
                {
                    File.Delete(pending);
                }
            }
            return true;
        }
    }

    private (JsonObject Document, string Revision) Load()
    {
        var file = path ?? throw new InvalidOperationException("An external configuration file is required.");
        var item = new FileInfo(file);
        if (!item.Exists || item.LinkTarget is not null || item.Length > 1024 * 1024)
        {
            throw new InvalidOperationException("The configuration must be a local JSON file smaller than 1 MiB.");
        }
        var content = File.ReadAllBytes(file);
        var offset = content.AsSpan().StartsWith("\ufeff"u8) ? 3 : 0;
        var root = JsonNode.Parse(content.AsSpan(offset), new JsonNodeOptions { PropertyNameCaseInsensitive = true },
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
            ?? throw new InvalidOperationException("Expected an object in the deployment file.");
        return (root, Convert.ToHexString(SHA256.HashData(content)));
    }

    private static IConfigurationRoot Bind(JsonObject document)
    {
        using var input = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(document));
        return new ConfigurationBuilder().AddJsonStream(input).Build();
    }

    private static JsonObject Section(JsonObject parent, string key)
    {
        if (parent[key] is JsonObject value)
        {
            return value;
        }
        var section = new JsonObject();
        parent[key] = section;
        return section;
    }
}
