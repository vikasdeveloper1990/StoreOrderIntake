using System.Text.Json;

namespace StoreOrderIntake.Models.Config;

/// <summary>The contents of capacity-config.json.</summary>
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
