namespace StoreOrderIntake.Models.Entities;

/// <summary>The latest version of an order and the decision made for it.</summary>
public class OrderRecord
{
    public string OrderId { get; set; } = "";
    public int Version { get; set; }
    public string? StoreId { get; set; }
    public string? Carrier { get; set; }
    public DateOnly? ShipDate { get; set; }
    public int ItemCount { get; set; }
    public OrderStatus Status { get; set; }
    public string ReasonCodes { get; set; } = ""; // comma-separated
    public DateTimeOffset DecidedAt { get; set; } // sentAt of the deciding message
}
