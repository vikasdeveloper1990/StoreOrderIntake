namespace StoreOrderIntake.Models.Config;

public class CapacityOverride
{
    public DateOnly Date { get; set; }
    public int MaxOrders { get; set; }
    public int MaxItems { get; set; }
    public string? Reason { get; set; }
}
