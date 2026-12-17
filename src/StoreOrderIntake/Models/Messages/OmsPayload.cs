namespace StoreOrderIntake.Models.Messages;

public class OmsPayload
{
    public string? StoreId { get; set; }
    public string? Carrier { get; set; }
    public string? ShipDate { get; set; } // a string, so a bad date becomes INVALID_ORDER instead of a parse error
    public List<OmsItem>? Items { get; set; }
}
