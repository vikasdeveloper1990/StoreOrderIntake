using StoreOrderIntake.Domain.Carriers;
using static StoreOrderIntake.Tests.TestData;

namespace StoreOrderIntake.Tests.Domain;

public class CarrierDeadlineCalculatorTests
{
    [Theory]
    // Detroit, before DST ends on 2026-11-01: EDT, UTC-4
    [InlineData("101", "PARCEL", "2026-10-30", "2026-10-30T11:00:00-04:00", "2026-10-30T15:00:00Z", "2026-10-30T15:30:00Z")]
    // Detroit, after DST ends: EST, UTC-5. Same local cutoff, different UTC instant.
    [InlineData("101", "PARCEL", "2026-11-02", "2026-11-02T11:00:00-05:00", "2026-11-02T16:00:00Z", "2026-11-02T16:30:00Z")]
    // LASTMILE: 16:00 pickup - 120 min = 14:00 cutoff, staging 15:30
    [InlineData("101", "LASTMILE", "2026-11-23", "2026-11-23T14:00:00-05:00", "2026-11-23T19:00:00Z", "2026-11-23T20:30:00Z")]
    // Chicago: CST, UTC-6
    [InlineData("245", "PARCEL", "2026-11-25", "2026-11-25T11:00:00-06:00", "2026-11-25T17:00:00Z", "2026-11-25T17:30:00Z")]
    public void Cutoff_and_staging_are_computed_in_store_local_time(
        string store, string carrier, string shipDate, string expectedCutoffLocal, string expectedCutoffUtc, string expectedStagingUtc)
    {
        var deadlines = CarrierDeadlineCalculator.Compute(Carrier(carrier), D(shipDate), Store(store).TimeZoneInfo);

        Assert.Equal(DateTimeOffset.Parse(expectedCutoffLocal), deadlines.OrderCutoff);
        Assert.Equal(DateTimeOffset.Parse(expectedCutoffLocal).Offset, deadlines.OrderCutoff.Offset);
        Assert.Equal(Utc(expectedCutoffUtc), deadlines.OrderCutoff.ToUniversalTime());
        Assert.Equal(Utc(expectedStagingUtc), deadlines.StagingDeadline.ToUniversalTime());
    }

    [Fact]
    public void Nonexistent_local_time_in_spring_forward_gap_moves_forward()
    {
        var tz = Store("101").TimeZoneInfo;
        var result = CarrierDeadlineCalculator.ToStoreTime(new DateTime(2026, 3, 8, 2, 30, 0), tz);

        Assert.Equal(Utc("2026-03-08T07:30:00Z"), result.ToUniversalTime()); // 03:30 EDT
    }
}
