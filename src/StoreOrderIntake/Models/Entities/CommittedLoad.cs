namespace StoreOrderIntake.Models.Entities;

/// <summary>Accepted orders and items for one store and ship date.</summary>
public class CommittedLoad
{
    public string StoreId { get; set; } = "";
    public DateOnly ShipDate { get; set; }
    public int Orders { get; set; }
    public int Items { get; set; }
}
