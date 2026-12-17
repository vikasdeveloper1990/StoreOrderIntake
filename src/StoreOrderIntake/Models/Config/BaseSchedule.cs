namespace StoreOrderIntake.Models.Config;

public class BaseSchedule
{
    public DateOnly EffectiveFrom { get; set; }

    /// <summary>Keyed by day name: "Monday" ... "Sunday".</summary>
    public Dictionary<string, DayCapacity> Days { get; set; } = [];
}
