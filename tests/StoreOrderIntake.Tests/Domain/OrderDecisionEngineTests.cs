using StoreOrderIntake.Domain.Decisions;
using static StoreOrderIntake.Domain.Decisions.ReasonCodes;
using static StoreOrderIntake.Tests.TestData;

namespace StoreOrderIntake.Tests.Domain;

public class OrderDecisionEngineTests
{
    private readonly OrderDecisionEngine _engine = new(Config);
    private static readonly DateTimeOffset EarlyMorning = Utc("2026-11-22T14:00:00Z");

    [Fact]
    public void Accepts_order_within_capacity_and_before_cutoff()
    {
        var decision = _engine.Decide(Order(qty: 4), EarlyMorning, Load.Empty);

        Assert.True(decision.Accepted);
        Assert.Empty(decision.ReasonCodes);
    }

    [Fact]
    public void Last_order_slot_can_be_taken_but_not_exceeded()
    {
        Assert.True(_engine.Decide(Order(), EarlyMorning, new Load(2, 0)).Accepted);
        Assert.Equal([NoOrderCapacity], _engine.Decide(Order(), EarlyMorning, new Load(3, 0)).ReasonCodes);
    }

    [Fact]
    public void Item_capacity_counts_sum_of_quantities()
    {
        var order = new OrderRequest("O", 1, "101", "PARCEL", D("2026-11-23"), [new("A", 2), new("B", 3)]);

        Assert.True(_engine.Decide(order, EarlyMorning, new Load(0, 7)).Accepted);              // 7 + 5 = 12
        Assert.Equal([NoItemCapacity], _engine.Decide(order, EarlyMorning, new Load(0, 8)).ReasonCodes); // 13
    }

    [Fact]
    public void Reports_every_failing_dimension()
    {
        // m-016 shape: a 4th order with 4 items on a 3 / 12 day that already holds 10 items.
        var decision = _engine.Decide(Order(carrier: "LASTMILE", qty: 4), Utc("2026-11-22T17:00:00Z"), new Load(3, 10));

        Assert.False(decision.Accepted);
        Assert.Equal([NoOrderCapacity, NoItemCapacity], decision.ReasonCodes);
    }

    [Fact]
    public void Combines_capacity_carrier_and_cutoff_failures()
    {
        // PARCEL blackout on 11-26, sent after the 11:00 EST cutoff, and the day is full.
        var decision = _engine.Decide(Order(shipDate: "2026-11-26", qty: 20), Utc("2026-11-26T16:01:00Z"), new Load(3, 0));

        Assert.Equal([NoOrderCapacity, NoItemCapacity, CarrierUnavailable, PastCutoff], decision.ReasonCodes);
    }

    [Fact]
    public void Shut_off_reports_only_store_shut_off_for_capacity()
    {
        var decision = _engine.Decide(Order(store: "245", shipDate: "2026-11-24"), Utc("2026-11-23T20:00:00Z"), Load.Empty);

        Assert.Equal([StoreShutOff], decision.ReasonCodes);
    }

    [Fact]
    public void Shut_off_still_reports_other_failing_dimensions()
    {
        var decision = _engine.Decide(Order(store: "245", shipDate: "2026-11-24"), Utc("2026-11-24T18:00:00Z"), Load.Empty);

        Assert.Equal([StoreShutOff, PastCutoff], decision.ReasonCodes);
    }

    [Fact]
    public void Carrier_not_assigned_to_store_is_unavailable()
    {
        var decision = _engine.Decide(Order(store: "245", carrier: "LASTMILE", shipDate: "2026-11-25"), Utc("2026-11-24T12:00:00Z"), Load.Empty);

        Assert.Equal([CarrierUnavailable], decision.ReasonCodes);
    }

    [Fact]
    public void Unknown_carrier_is_unavailable()
    {
        var decision = _engine.Decide(Order(carrier: "DRONE"), EarlyMorning, Load.Empty);

        Assert.Equal([CarrierUnavailable], decision.ReasonCodes);
    }

    [Theory]
    [InlineData("2026-11-23T15:59:59Z", true)]
    [InlineData("2026-11-23T16:00:00Z", true)]  // exactly at the 11:00 EST cutoff: still on time (assumption)
    [InlineData("2026-11-23T16:00:01Z", false)]
    public void Cutoff_boundary_is_inclusive(string sentAt, bool accepted)
    {
        Assert.Equal(accepted, _engine.Decide(Order(), Utc(sentAt), Load.Empty).Accepted);
    }

    [Theory]
    // Same UTC clock time, opposite results across the DST change (m-011 vs m-012)
    [InlineData("2026-10-30", "2026-10-30T15:30:00Z", false)] // 11:30 EDT, after cutoff
    [InlineData("2026-11-02", "2026-11-02T15:30:00Z", true)]  // 10:30 EST, before cutoff
    public void Cutoff_respects_daylight_saving(string shipDate, string sentAt, bool accepted)
    {
        Assert.Equal(accepted, _engine.Decide(Order(shipDate: shipDate), Utc(sentAt), Load.Empty).Accepted);
    }

    [Fact]
    public void Cutoff_uses_the_stores_own_time_zone()
    {
        // 16:30Z is 10:30 in Chicago (before cutoff) but 11:30 in Detroit (after).
        var sentAt = Utc("2026-11-25T16:30:00Z");

        Assert.True(_engine.Decide(Order(store: "245", shipDate: "2026-11-25"), sentAt, Load.Empty).Accepted);
        Assert.Equal([PastCutoff], _engine.Decide(Order(store: "101", shipDate: "2026-11-25"), sentAt, Load.Empty).ReasonCodes);
    }

    [Fact]
    public void Ship_date_in_the_past_is_past_cutoff()
    {
        Assert.Equal([PastCutoff], _engine.Decide(Order(shipDate: "2026-11-20"), EarlyMorning, Load.Empty).ReasonCodes);
    }

    [Fact]
    public void Unknown_store_and_zero_quantity_are_rejected_as_invalid()
    {
        var decision = _engine.Decide(Order(store: "999", qty: 0), EarlyMorning, Load.Empty);

        Assert.Equal([UnknownStore, InvalidOrder], decision.ReasonCodes);
    }

    [Fact]
    public void Missing_items_or_ship_date_is_invalid()
    {
        var noItems = new OrderRequest("O", 1, "101", "PARCEL", D("2026-11-23"), []);
        var noDate = new OrderRequest("O", 1, "101", "PARCEL", null, [new("A", 1)]);

        Assert.Equal([InvalidOrder], _engine.Decide(noItems, EarlyMorning, Load.Empty).ReasonCodes);
        Assert.Equal([InvalidOrder], _engine.Decide(noDate, EarlyMorning, Load.Empty).ReasonCodes);
    }
}
