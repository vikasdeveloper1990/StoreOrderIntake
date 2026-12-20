namespace StoreOrderIntake.Models.Domain;

public record OrderLine
{
    public string? Sku { get; init; }
    public int Qty { get; init; }

    public OrderLine(string? sku, int qty)
    {
        Sku = sku;
        Qty = qty;
    }
}
