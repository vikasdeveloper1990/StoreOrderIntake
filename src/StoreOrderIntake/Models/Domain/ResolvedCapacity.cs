namespace StoreOrderIntake.Models.Domain;

/// <summary>A store's capacity for one date, and where it came from.</summary>
public record ResolvedCapacity
{
    public int MaxOrders { get; init; }
    public int MaxItems { get; init; }
    public CapacitySource Source { get; init; }

    public ResolvedCapacity(int maxOrders, int maxItems, CapacitySource source)
    {
        MaxOrders = maxOrders;
        MaxItems = maxItems;
        Source = source;
    }
}
