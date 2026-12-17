using System.Globalization;
using System.Text.Json;
using StoreOrderIntake.Domain.Decisions;

namespace StoreOrderIntake.Infrastructure.Messaging;

/// <summary>
/// The wire contract from OMS. Every field is nullable on purpose, so a malformed message can still be
/// read, validated and reported instead of failing deserialization.
/// </summary>
public sealed class OmsMessage
{
    public string? MessageId { get; init; }
    public string? Type { get; init; }
    public string? OrderId { get; init; }
    public int? Version { get; init; }
    public DateTimeOffset? SentAt { get; init; }
    public OmsOrderPayload? Payload { get; init; }

    public static class Types
    {
        public const string OrderCreated = "OrderCreated";
        public const string OrderUpdated = "OrderUpdated";
    }

    /// <summary>Envelope problems mean we can't even identify the order version, so the message is dead-lettered.</summary>
    public string? ValidateEnvelope()
    {
        if (string.IsNullOrWhiteSpace(MessageId)) return "Missing messageId.";
        if (string.IsNullOrWhiteSpace(OrderId)) return "Missing orderId.";
        if (Version is null or < 1) return "Missing or invalid version.";
        if (SentAt is null) return "Missing sentAt.";
        if (Type is not (Types.OrderCreated or Types.OrderUpdated)) return $"Unsupported message type '{Type}'.";
        return null;
    }

    /// <summary>Each message carries a full order snapshot, so Created and Updated map the same way.</summary>
    public OrderRequest ToOrderRequest() => new(
        OrderId!,
        Version!.Value,
        Payload?.StoreId,
        Payload?.Carrier,
        DateOnly.TryParseExact(Payload?.ShipDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
        Payload?.Items?.Select(i => new OrderLine(i.Sku, i.Qty)).ToList() ?? []);
}

public sealed class OmsOrderPayload
{
    public string? StoreId { get; init; }
    public string? Carrier { get; init; }

    /// <summary>A string, not DateOnly, so a bad date is reported as INVALID_ORDER rather than failing to parse.</summary>
    public string? ShipDate { get; init; }

    public List<OmsOrderItem>? Items { get; init; }
}

public sealed class OmsOrderItem
{
    public string? Sku { get; init; }
    public int Qty { get; init; }
}

public static class OmsMessageParser
{
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Parses one message. Returns null with an error when its shape can't be read at all.</summary>
    public static OmsMessage? TryParse(JsonElement element, out string? error)
    {
        try
        {
            error = null;
            return element.Deserialize<OmsMessage>(JsonOptions);
        }
        catch (JsonException ex)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>Parses a JSON array of messages, keeping arrival order. Unreadable entries are returned as errors.</summary>
    public static IReadOnlyList<(int Index, OmsMessage? Message, string? Error)> ParseArray(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.EnumerateArray()
            .Select((e, i) => (i, TryParse(e, out var err), err))
            .ToList();
    }
}
