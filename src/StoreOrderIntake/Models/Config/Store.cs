namespace StoreOrderIntake.Models.Config;

public class Store
{
    public string StoreId { get; set; } = "";
    public string TimeZone { get; set; } = "";
    public List<string> Carriers { get; set; } = [];
    public List<BaseSchedule> BaseSchedules { get; set; } = [];
    public List<CapacityOverride> Overrides { get; set; } = [];
    public List<ShutOff> ShutOffs { get; set; } = [];

    public TimeZoneInfo GetTimeZone() => TimeZoneInfo.FindSystemTimeZoneById(TimeZone);
}
