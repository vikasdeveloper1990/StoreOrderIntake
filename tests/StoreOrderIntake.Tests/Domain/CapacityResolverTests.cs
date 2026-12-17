using StoreOrderIntake.Domain.Capacity;
using StoreOrderIntake.Domain.Configuration;
using static StoreOrderIntake.Tests.TestData;

namespace StoreOrderIntake.Tests.Domain;

public class CapacityResolverTests
{
    [Fact]
    public void Base_schedule_uses_day_of_week()
    {
        var monday = CapacityResolver.Resolve(Store("101"), D("2026-11-23"));
        var saturday = CapacityResolver.Resolve(Store("101"), D("2026-11-28"));

        Assert.Equal((3, 12, CapacitySource.Base), (monday.MaxOrders, monday.MaxItems, monday.Source));
        Assert.Equal((2, 8), (saturday.MaxOrders, saturday.MaxItems));
    }

    [Theory]
    [InlineData("2026-11-27", 10, 40)] // Friday before the new schedule: the original schedule still applies
    [InlineData("2026-11-30", 4, 10)]  // effectiveFrom day itself: the new schedule applies
    [InlineData("2026-12-04", 4, 10)]  // after it
    public void Latest_effective_base_schedule_on_or_before_date_wins(string date, int orders, int items)
    {
        var capacity = CapacityResolver.Resolve(Store("245"), D(date));

        Assert.Equal(CapacitySource.Base, capacity.Source);
        Assert.Equal((orders, items), (capacity.MaxOrders, capacity.MaxItems));
    }

    [Fact]
    public void Override_replaces_base_values()
    {
        var capacity = CapacityResolver.Resolve(Store("101"), D("2026-11-27"));

        Assert.Equal((5, 20, CapacitySource.Override), (capacity.MaxOrders, capacity.MaxItems, capacity.Source));
        Assert.Equal("Black Friday staffing", capacity.Detail);
    }

    [Fact]
    public void Shut_off_takes_precedence_over_override_on_same_date()
    {
        // Store 245 has both a "Promo surge" override (20/60) and an "Ice storm" shut-off on 11-24.
        var capacity = CapacityResolver.Resolve(Store("245"), D("2026-11-24"));

        Assert.Equal((0, 0, CapacitySource.ShutOff), (capacity.MaxOrders, capacity.MaxItems, capacity.Source));
        Assert.Equal("Ice storm", capacity.Detail);
    }

    [Fact]
    public void Sunday_is_zero_capacity_from_base_not_a_shut_off()
    {
        var capacity = CapacityResolver.Resolve(Store("101"), D("2026-11-29"));

        Assert.Equal((0, 0, CapacitySource.Base), (capacity.MaxOrders, capacity.MaxItems, capacity.Source));
    }

    [Fact]
    public void Date_before_any_schedule_has_no_capacity()
    {
        var capacity = CapacityResolver.Resolve(Store("101"), D("2025-12-01"));

        Assert.Equal((0, 0, CapacitySource.None), (capacity.MaxOrders, capacity.MaxItems, capacity.Source));
    }

    [Fact]
    public void Missing_day_in_schedule_means_zero()
    {
        var store = new StoreConfig
        {
            StoreId = "X",
            TimeZone = "America/Detroit",
            BaseSchedules = [new BaseSchedule { EffectiveFrom = D("2026-01-01"), Days = new Dictionary<string, DailyLimit> { ["Monday"] = new(1, 1) } }],
        };

        Assert.Equal(0, CapacityResolver.Resolve(store, D("2026-11-24")).MaxOrders); // Tuesday is missing
        Assert.Equal(1, CapacityResolver.Resolve(store, D("2026-11-23")).MaxOrders);
    }
}
