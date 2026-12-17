using System.Text.Json;

namespace StoreOrderIntake.Configuration;

public class CapacityConfig
{
    public List<Store> Stores { get; set; } = [];
    public List<Carrier> Carriers { get; set; } = [];

    public Store? FindStore(string? storeId) => Stores.FirstOrDefault(s => s.StoreId == storeId);

    public Carrier? FindCarrier(string? carrierCode) => Carriers.FirstOrDefault(c => c.CarrierCode == carrierCode);

    public static CapacityConfig Load(string path)
    {
        var config = JsonSerializer.Deserialize<CapacityConfig>(File.ReadAllText(path), JsonSerializerOptions.Web)
                     ?? throw new InvalidOperationException($"Capacity config '{path}' is empty.");

        // Fail at startup, not on the first order, if a time zone is wrong.
        foreach (var store in config.Stores)
            _ = store.GetTimeZone();

        return config;
    }
}

public class Store
{
    public string StoreId { get; set; } = "";
    public string TimeZone { get; set; } = "";
    public List<string> Carriers { get; set; } = [];
    public List<BaseSchedule> BaseSchedules { get; set; } = [];
    public List<CapacityOverride> Overrides { get; set; } = [];
    public List<ShutOff> ShutOffs { get; set; } = [];

    public TimeZoneInfo GetTimeZone() => TimeZoneInfo.FindSystemTimeZoneById(TimeZone);
}

public class BaseSchedule
{
    public DateOnly EffectiveFrom { get; set; }

    /// <summary>Keyed by day name: "Monday" ... "Sunday".</summary>
    public Dictionary<string, DayCapacity> Days { get; set; } = [];
}

public class DayCapacity
{
    public int MaxOrders { get; set; }
    public int MaxItems { get; set; }
}

public class CapacityOverride
{
    public DateOnly Date { get; set; }
    public int MaxOrders { get; set; }
    public int MaxItems { get; set; }
    public string? Reason { get; set; }
}

public class ShutOff
{
    public DateOnly Date { get; set; }
    public string? Reason { get; set; }
}

public class Carrier
{
    public string CarrierCode { get; set; } = "";
    public PickupWindow PickupWindow { get; set; } = new();
    public int FulfillmentBufferMinutes { get; set; }
    public int StagingBufferMinutes { get; set; }
    public List<DateOnly> BlackoutDates { get; set; } = [];
}

public class PickupWindow
{
    /// <summary>Local time, "HH:mm".</summary>
    public string Start { get; set; } = "";
    public string End { get; set; } = "";
}
