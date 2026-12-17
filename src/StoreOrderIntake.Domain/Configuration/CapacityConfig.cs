using System.Text.Json.Serialization;

namespace StoreOrderIntake.Domain.Configuration;

/// <summary>Root of <c>capacity-config.json</c>. Treated as an immutable snapshot once loaded.</summary>
public sealed class CapacityConfig
{
    public IReadOnlyList<StoreConfig> Stores { get; init; } = [];
    public IReadOnlyList<CarrierConfig> Carriers { get; init; } = [];

    public StoreConfig? FindStore(string? storeId) =>
        storeId is null ? null : Stores.FirstOrDefault(s => s.StoreId == storeId);

    public CarrierConfig? FindCarrier(string? carrierCode) =>
        carrierCode is null ? null : Carriers.FirstOrDefault(c => c.CarrierCode == carrierCode);
}

public sealed class StoreConfig
{
    private TimeZoneInfo? _timeZone;

    public required string StoreId { get; init; }

    /// <summary>IANA time zone id, for example <c>America/Detroit</c>.</summary>
    public required string TimeZone { get; init; }

    public IReadOnlyList<string> Carriers { get; init; } = [];
    public IReadOnlyList<BaseSchedule> BaseSchedules { get; init; } = [];
    public IReadOnlyList<CapacityOverride> Overrides { get; init; } = [];
    public IReadOnlyList<ShutOff> ShutOffs { get; init; } = [];

    /// <summary>.NET resolves IANA ids on every OS (it uses ICU on Windows).</summary>
    [JsonIgnore]
    public TimeZoneInfo TimeZoneInfo => _timeZone ??= TimeZoneInfo.FindSystemTimeZoneById(TimeZone);

    public bool HasCarrier(string? carrierCode) => carrierCode is not null && Carriers.Contains(carrierCode);
}

public sealed class BaseSchedule
{
    public required DateOnly EffectiveFrom { get; init; }

    /// <summary>Keyed by day name (<c>Monday</c> … <c>Sunday</c>). A missing day means zero capacity.</summary>
    public IReadOnlyDictionary<string, DailyLimit> Days { get; init; } = new Dictionary<string, DailyLimit>();

    public DailyLimit For(DayOfWeek day) =>
        Days.FirstOrDefault(kv => string.Equals(kv.Key, day.ToString(), StringComparison.OrdinalIgnoreCase)).Value
        ?? DailyLimit.Zero;
}

public sealed record DailyLimit(int MaxOrders, int MaxItems)
{
    public static readonly DailyLimit Zero = new(0, 0);
}

public sealed class CapacityOverride
{
    public required DateOnly Date { get; init; }
    public required int MaxOrders { get; init; }
    public required int MaxItems { get; init; }
    public string? Reason { get; init; }
}

public sealed class ShutOff
{
    public required DateOnly Date { get; init; }
    public string? Reason { get; init; }
}

public sealed class CarrierConfig
{
    public required string CarrierCode { get; init; }
    public required PickupWindow PickupWindow { get; init; }
    public int FulfillmentBufferMinutes { get; init; }
    public int StagingBufferMinutes { get; init; }
    public IReadOnlyList<DateOnly> BlackoutDates { get; init; } = [];

    public bool IsBlackedOut(DateOnly date) => BlackoutDates.Contains(date);
}

public sealed class PickupWindow
{
    [JsonConverter(typeof(HourMinuteTimeOnlyConverter))]
    public required TimeOnly Start { get; init; }

    [JsonConverter(typeof(HourMinuteTimeOnlyConverter))]
    public required TimeOnly End { get; init; }
}
