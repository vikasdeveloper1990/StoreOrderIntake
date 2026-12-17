using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace StoreOrderIntake.Domain.Configuration;

public static class CapacityConfigLoader
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static CapacityConfig LoadFromFile(string path) => Parse(File.ReadAllText(path));

    public static CapacityConfig Parse(string json)
    {
        var config = JsonSerializer.Deserialize<CapacityConfig>(json, Options)
                     ?? throw new InvalidOperationException("Capacity config is empty.");
        Validate(config);
        return config;
    }

    /// <summary>Fail fast at startup instead of making bad decisions later.</summary>
    private static void Validate(CapacityConfig config)
    {
        var errors = new List<string>();
        foreach (var store in config.Stores)
        {
            try { _ = store.TimeZoneInfo; }
            catch (TimeZoneNotFoundException) { errors.Add($"Store {store.StoreId}: unknown time zone '{store.TimeZone}'."); }

            foreach (var carrier in store.Carriers.Where(c => config.FindCarrier(c) is null))
                errors.Add($"Store {store.StoreId}: carrier '{carrier}' is not defined.");
        }

        foreach (var dup in config.Stores.GroupBy(s => s.StoreId).Where(g => g.Count() > 1))
            errors.Add($"Store {dup.Key} is defined more than once.");

        if (errors.Count > 0)
            throw new InvalidOperationException("Invalid capacity config: " + string.Join(" ", errors));
    }
}

/// <summary>The config uses <c>"12:00"</c>, which the default TimeOnly converter does not accept.</summary>
public sealed class HourMinuteTimeOnlyConverter : JsonConverter<TimeOnly>
{
    private static readonly string[] Formats = ["HH:mm", "HH:mm:ss"];

    public override TimeOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        TimeOnly.ParseExact(reader.GetString()!, Formats, CultureInfo.InvariantCulture);

    public override void Write(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value.ToString("HH:mm", CultureInfo.InvariantCulture));
}
