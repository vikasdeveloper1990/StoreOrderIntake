namespace StoreOrderIntake.Models.Domain;

public record Order(string? StoreId, string? Carrier, DateOnly? ShipDate, List<OrderLine> Items)
{
    public int ItemCount => Items.Sum(i => i.Qty);
}
