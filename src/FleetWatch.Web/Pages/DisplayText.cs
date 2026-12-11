using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Localization;

namespace FleetWatch.Web.Pages;

public static class DisplayText
{
    public static IReadOnlyList<string> Supplies { get; } = ["Black", "Cyan", "Magenta", "Yellow", "ImagingUnit"];
    public static IReadOnlyList<string> Components { get; } = ["session", "application", "printerQueue"];

    public static string Get(IStringLocalizer<UiText> text, string key, string fallback)
    {
        var localized = text[key];
        return localized.ResourceNotFound ? fallback : localized.Value;
    }

    public static string Time(DateTimeOffset? timestamp) => timestamp is { } value
        ? value.UtcDateTime.ToString("g", CultureInfo.CurrentCulture) + " UTC"
        : "—";

    public static int? Level(JsonElement? metrics, string supply)
    {
        if (metrics is not { ValueKind: JsonValueKind.Object } data ||
            !data.TryGetProperty("supplies", out var values) || values.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        int? lowest = null;
        foreach (var value in values.EnumerateArray())
        {
            if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("key", out var key) &&
                key.ValueKind == JsonValueKind.String && key.GetString() == supply &&
                value.TryGetProperty("percent", out var percent) && percent.ValueKind == JsonValueKind.Number &&
                percent.TryGetInt32(out var number) && number is >= 0 and <= 100)
            {
                lowest = Math.Min(lowest ?? number, number);
            }
        }
        return lowest;
    }

    public static string Component(JsonElement? metrics, string property) =>
        metrics is { ValueKind: JsonValueKind.Object } data && data.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() ?? "Unknown" : "Unknown";

    public static string? MetricString(JsonElement? metrics, string property) =>
        metrics is { ValueKind: JsonValueKind.Object } data && data.TryGetProperty(property, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static string SupplyAvailability(JsonElement? metrics, string requested)
    {
        if (metrics is { ValueKind: JsonValueKind.Object } data && data.TryGetProperty("supplies", out var supplies) &&
            supplies.ValueKind == JsonValueKind.Array)
        {
            foreach (var supply in supplies.EnumerateArray())
            {
                if (MetricString(supply, "key") == requested)
                {
                    return MetricString(supply, "state") ?? "Unknown";
                }
            }
        }
        return "Unavailable";
    }
}
