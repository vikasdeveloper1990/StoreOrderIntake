using StoreOrderIntake.Domain.Configuration;
using StoreOrderIntake.Domain.Decisions;

namespace StoreOrderIntake.Tests;

internal static class TestData
{
    public static string DataPath(string file) => Path.Combine(AppContext.BaseDirectory, "data", file);

    /// <summary>The provided assessment config, loaded the same way the app loads it.</summary>
    public static CapacityConfig Config { get; } = CapacityConfigLoader.LoadFromFile(DataPath("capacity-config.json"));

    public static StoreConfig Store(string id) => Config.FindStore(id)!;
    public static CarrierConfig Carrier(string code) => Config.FindCarrier(code)!;

    public static DateOnly D(string yyyyMmDd) => DateOnly.ParseExact(yyyyMmDd, "yyyy-MM-dd");
    public static DateTimeOffset Utc(string iso) => DateTimeOffset.Parse(iso, null, System.Globalization.DateTimeStyles.AssumeUniversal);

    public static OrderRequest Order(
        string store = "101", string carrier = "PARCEL", string shipDate = "2026-11-23", int qty = 1,
        string orderId = "O-T", int version = 1) =>
        new(orderId, version, store, carrier, D(shipDate), [new OrderLine("SKU-1", qty)]);
}
