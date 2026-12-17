using StoreOrderIntake.Rules;
using static StoreOrderIntake.Tests.TestData;

namespace StoreOrderIntake.Tests.Rules;

public class CarrierDeadlineCalculatorTests
{
    [Theory]
    // Detroit before DST ends on 2026-11-01 (EDT, UTC-4)
    [InlineData("101", "PARCEL", "2026-10-30", "2026-10-30T11:00:00-04:00", "2026-10-30T11:30:00-04:00")]
    // Detroit after DST ends (EST, UTC-5): same local time, an hour later in UTC
    [InlineData("101", "PARCEL", "2026-11-02", "2026-11-02T11:00:00-05:00", "2026-11-02T11:30:00-05:00")]
    // LASTMILE: pickup 16:00, cutoff 120 minutes before, staging 30 minutes before
    [InlineData("101", "LASTMILE", "2026-11-23", "2026-11-23T14:00:00-05:00", "2026-11-23T15:30:00-05:00")]
    // Chicago (CST, UTC-6)
    [InlineData("245", "PARCEL", "2026-11-25", "2026-11-25T11:00:00-06:00", "2026-11-25T11:30:00-06:00")]
    public void Deadlines_are_local_store_time_on_the_ship_date(string store, string carrier, string shipDate, string cutoff, string staging)
    {
        var deadlines = CarrierDeadlineCalculator.Calculate(Config.FindCarrier(carrier)!, Date(shipDate), Store(store).GetTimeZone());

        Assert.Equal(DateTimeOffset.Parse(cutoff), deadlines.OrderCutoff);
        Assert.Equal(DateTimeOffset.Parse(cutoff).Offset, deadlines.OrderCutoff.Offset);
        Assert.Equal(DateTimeOffset.Parse(staging), deadlines.StagingDeadline);
    }
}
