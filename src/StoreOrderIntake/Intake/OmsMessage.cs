using System.Globalization;
using StoreOrderIntake.Rules;

namespace StoreOrderIntake.Intake;

/// <summary>
/// A message from OMS. The fields are nullable so a message with missing data can still be read and
/// reported instead of failing to deserialize.
/// </summary>
public class OmsMessage
{
    public string? MessageId { get; set; }
    public string? Type { get; set; }
    public string? OrderId { get; set; }
    public int? Version { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public OmsPayload? Payload { get; set; }

    /// <summary>
    /// Returns why the message can't be processed at all, or null if it can. A message that fails here has
    /// no usable id, version or time, so it can't be tied to an order version and is dropped and logged.
    /// </summary>
    public string? GetEnvelopeError()
    {
        if (string.IsNullOrWhiteSpace(MessageId)) return "Missing messageId";
        if (string.IsNullOrWhiteSpace(OrderId)) return "Missing orderId";
        if (Version is null or < 1) return "Missing or invalid version";
        if (SentAt == null) return "Missing sentAt";
        if (Type is not ("OrderCreated" or "OrderUpdated")) return $"Unsupported type '{Type}'";
        return null;
    }

    /// <summary>OrderCreated and OrderUpdated both carry the full order, so both map the same way.</summary>
    public Order ToOrder()
    {
        DateOnly? shipDate = DateOnly.TryParseExact(Payload?.ShipDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

        var items = Payload?.Items?.Select(i => new OrderLine(i.Sku, i.Qty)).ToList() ?? [];

        return new Order(Payload?.StoreId, Payload?.Carrier, shipDate, items);
    }
}

public class OmsPayload
{
    public string? StoreId { get; set; }
    public string? Carrier { get; set; }
    public string? ShipDate { get; set; } // a string, so a bad date becomes INVALID_ORDER instead of a parse error
    public List<OmsItem>? Items { get; set; }
}

public class OmsItem
{
    public string? Sku { get; set; }
    public int Qty { get; set; }
}
