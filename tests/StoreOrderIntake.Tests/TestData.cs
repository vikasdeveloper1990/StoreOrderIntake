using System.Text.Json;
using StoreOrderIntake.Models.Config;
using StoreOrderIntake.Models.Domain;
using StoreOrderIntake.Models.Messages;
using StoreOrderIntake.Rules;

namespace StoreOrderIntake.Tests;

/// <summary>Helpers built on the provided assessment data.</summary>
public static class TestData
{
    public static readonly CapacityConfig Config = CapacityConfig.Load(DataFile("capacity-config.json"));

    public static string DataFile(string name) => Path.Combine(AppContext.BaseDirectory, "data", name);

    public static List<OmsMessage> ProvidedMessages() =>
        JsonSerializer.Deserialize<List<OmsMessage>>(File.ReadAllText(DataFile("order-messages.json")), JsonSerializerOptions.Web)!;

    public static Store Store(string id) => Config.FindStore(id)!;

    public static DateOnly Date(string value) => DateOnly.Parse(value);

    public static DateTimeOffset Utc(string value) => DateTimeOffset.Parse(value);

    public static Order Order(string store = "101", string carrier = "PARCEL", string shipDate = "2026-11-23", int qty = 1) =>
        new(store, carrier, Date(shipDate), [new OrderLine("SKU-1", qty)]);

    public static OmsMessage Message(
        string messageId, string orderId, int version = 1, int qty = 1, string shipDate = "2026-11-23",
        string store = "101", string carrier = "PARCEL", string sentAt = "2026-11-22T14:00:00Z") => new()
    {
        MessageId = messageId,
        OrderId = orderId,
        Version = version,
        Type = version == 1 ? "OrderCreated" : "OrderUpdated",
        SentAt = Utc(sentAt),
        Payload = new OmsPayload
        {
            StoreId = store,
            Carrier = carrier,
            ShipDate = shipDate,
            Items = [new OmsItem { Sku = "SKU-1", Qty = qty }],
        },
    };
}
