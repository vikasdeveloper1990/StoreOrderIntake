namespace StoreOrderIntake.Models.Config;

public class Carrier
{
    public string CarrierCode { get; set; } = "";
    public PickupWindow PickupWindow { get; set; } = new();
    public int FulfillmentBufferMinutes { get; set; }
    public int StagingBufferMinutes { get; set; }
    public List<DateOnly> BlackoutDates { get; set; } = [];
}
