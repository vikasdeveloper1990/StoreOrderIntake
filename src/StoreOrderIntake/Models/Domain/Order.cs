namespace StoreOrderIntake.Models.Domain;

/// <summary>An order as the rules see it, built from an OMS message.</summary>
public record Order
{
    public string? StoreId { get; init; }
    public string? Carrier { get; init; }
    public DateOnly? ShipDate { get; init; } // null when the message's date could not be read
    public List<OrderLine> Items { get; init; }

    public Order(string? storeId, string? carrier, DateOnly? shipDate, List<OrderLine> items)
    {
        StoreId = storeId;
        Carrier = carrier;
        ShipDate = shipDate;
        Items = items;
    }

    /// <summary>Total quantity across all lines.</summary>
    public int ItemCount => Items.Sum(i => i.Qty);
}
