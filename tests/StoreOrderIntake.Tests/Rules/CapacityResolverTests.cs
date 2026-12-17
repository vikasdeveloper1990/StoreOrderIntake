using StoreOrderIntake.Models.Config;
using StoreOrderIntake.Models.Domain;
using StoreOrderIntake.Rules;
using static StoreOrderIntake.Tests.TestData;

namespace StoreOrderIntake.Tests.Rules;

public class CapacityResolverTests
{
    [Theory]
    [InlineData("101", "2026-11-23", 3, 12)] // Monday
    [InlineData("101", "2026-11-28", 2, 8)]  // Saturday
    [InlineData("245", "2026-11-27", 10, 40)] // before the second schedule starts
    [InlineData("245", "2026-11-30", 4, 10)]  // the day the second schedule starts
    [InlineData("245", "2026-12-04", 4, 10)]  // after it
    public void Uses_latest_base_schedule_effective_on_or_before_the_date(string store, string date, int maxOrders, int maxItems)
    {
        var capacity = CapacityResolver.Resolve(Store(store), Date(date));

        Assert.Equal(new ResolvedCapacity(maxOrders, maxItems, CapacitySource.Base), capacity);
    }

    [Fact]
    public void Override_replaces_base_schedule()
    {
        var capacity = CapacityResolver.Resolve(Store("101"), Date("2026-11-27"));

        Assert.Equal(new ResolvedCapacity(5, 20, CapacitySource.Override), capacity);
    }

    [Fact]
    public void Shut_off_beats_override_on_the_same_date()
    {
        var capacity = CapacityResolver.Resolve(Store("245"), Date("2026-11-24"));

        Assert.Equal(new ResolvedCapacity(0, 0, CapacitySource.ShutOff), capacity);
    }

    [Fact]
    public void Sunday_has_zero_capacity_from_the_base_schedule()
    {
        var capacity = CapacityResolver.Resolve(Store("101"), Date("2026-11-29"));

        Assert.Equal(new ResolvedCapacity(0, 0, CapacitySource.Base), capacity);
    }

    [Fact]
    public void No_capacity_before_any_schedule_is_effective()
    {
        var capacity = CapacityResolver.Resolve(Store("101"), Date("2025-12-01"));

        Assert.Equal(new ResolvedCapacity(0, 0, CapacitySource.None), capacity);
    }

    [Fact]
    public void Day_missing_from_schedule_has_zero_capacity()
    {
        var store = new Store
        {
            BaseSchedules = [new BaseSchedule { EffectiveFrom = Date("2026-01-01"), Days = new() { ["Monday"] = new DayCapacity { MaxOrders = 1, MaxItems = 1 } } }],
        };

        Assert.Equal(0, CapacityResolver.Resolve(store, Date("2026-11-24")).MaxOrders); // Tuesday
    }
}
