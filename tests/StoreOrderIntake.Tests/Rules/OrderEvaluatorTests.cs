using StoreOrderIntake.Models.Domain;
using StoreOrderIntake.Rules;
using static StoreOrderIntake.Models.Domain.ReasonCodes;
using static StoreOrderIntake.Tests.TestData;

namespace StoreOrderIntake.Tests.Rules;

public class OrderEvaluatorTests
{
    private static readonly DateTimeOffset DayBefore = Utc("2026-11-22T14:00:00Z");
    private readonly OrderEvaluator _evaluator = new(Config);

    private List<string> Reasons(Order order, DateTimeOffset sentAt, int orders = 0, int items = 0) =>
        _evaluator.Evaluate(order, sentAt, orders, items).ReasonCodes;

    [Fact]
    public void Accepts_order_that_fits_and_is_on_time()
    {
        var decision = _evaluator.Evaluate(Order(qty: 4), DayBefore, 0, 0);

        Assert.True(decision.Accepted);
        Assert.Empty(decision.ReasonCodes);
    }

    [Fact]
    public void Last_order_slot_can_be_taken_but_not_exceeded()
    {
        Assert.Empty(Reasons(Order(), DayBefore, orders: 2));
        Assert.Equal([NoOrderCapacity], Reasons(Order(), DayBefore, orders: 3));
    }

    [Fact]
    public void Item_capacity_uses_the_sum_of_quantities()
    {
        var order = new Order("101", "PARCEL", Date("2026-11-23"), [new("A", 2), new("B", 3)]);

        Assert.Empty(Reasons(order, DayBefore, items: 7));                  // 7 + 5 = 12
        Assert.Equal([NoItemCapacity], Reasons(order, DayBefore, items: 8)); // 13
    }

    [Fact]
    public void Lists_every_failing_reason()
    {
        // Full day, too many items, PARCEL blackout (11-26) and sent after the 11:00 EST cutoff.
        var reasons = Reasons(Order(shipDate: "2026-11-26", qty: 20), Utc("2026-11-26T16:01:00Z"), orders: 3);

        Assert.Equal([NoOrderCapacity, NoItemCapacity, CarrierUnavailable, PastCutoff], reasons);
    }

    [Fact]
    public void Shut_off_is_reported_instead_of_capacity_codes()
    {
        Assert.Equal([StoreShutOff], Reasons(Order("245", shipDate: "2026-11-24"), Utc("2026-11-23T20:00:00Z")));
    }

    [Fact]
    public void Shut_off_still_reports_other_failures()
    {
        Assert.Equal([StoreShutOff, PastCutoff], Reasons(Order("245", shipDate: "2026-11-24"), Utc("2026-11-24T18:00:00Z")));
    }

    [Fact]
    public void Zero_capacity_day_is_not_a_shut_off()
    {
        Assert.Equal([NoOrderCapacity, NoItemCapacity], Reasons(Order(shipDate: "2026-11-29"), DayBefore)); // Sunday
    }

    [Theory]
    [InlineData("245", "LASTMILE", "2026-11-25")] // carrier not assigned to the store
    [InlineData("101", "DRONE", "2026-11-23")]    // carrier doesn't exist
    [InlineData("101", "PARCEL", "2026-11-26")]   // blackout date
    public void Carrier_must_be_assigned_and_not_blacked_out(string store, string carrier, string shipDate)
    {
        Assert.Equal([CarrierUnavailable], Reasons(Order(store, carrier, shipDate), DayBefore));
    }

    [Theory]
    [InlineData("2026-11-23T15:59:59Z", true)]
    [InlineData("2026-11-23T16:00:00Z", true)] // exactly at the 11:00 EST cutoff is still on time
    [InlineData("2026-11-23T16:00:01Z", false)]
    public void Cutoff_boundary(string sentAt, bool accepted)
    {
        Assert.Equal(accepted, _evaluator.Evaluate(Order(), Utc(sentAt), 0, 0).Accepted);
    }

    [Theory]
    [InlineData("2026-10-30", false)] // 15:30Z = 11:30 EDT, after the cutoff
    [InlineData("2026-11-02", true)]  // 15:30Z = 10:30 EST, before the cutoff
    public void Cutoff_follows_daylight_saving(string shipDate, bool accepted)
    {
        Assert.Equal(accepted, _evaluator.Evaluate(Order(shipDate: shipDate), Utc($"{shipDate}T15:30:00Z"), 0, 0).Accepted);
    }

    [Fact]
    public void Cutoff_uses_the_stores_own_time_zone()
    {
        var sentAt = Utc("2026-11-25T16:30:00Z"); // 10:30 in Chicago, 11:30 in Detroit

        Assert.Empty(Reasons(Order("245", shipDate: "2026-11-25"), sentAt));
        Assert.Equal([PastCutoff], Reasons(Order("101", shipDate: "2026-11-25"), sentAt));
    }

    [Fact]
    public void Ship_date_in_the_past_is_past_cutoff()
    {
        Assert.Equal([PastCutoff], Reasons(Order(shipDate: "2026-11-20"), DayBefore));
    }

    [Fact]
    public void Unknown_store_and_bad_quantity_are_rejected_as_invalid()
    {
        Assert.Equal([UnknownStore, InvalidOrder], Reasons(Order("999", qty: 0), DayBefore));
    }

    [Theory]
    [InlineData(null, "2026-11-23", 1)]    // no carrier
    [InlineData("PARCEL", null, 1)]        // no or unparseable ship date
    [InlineData("PARCEL", "2026-11-23", -1)] // negative quantity
    public void Incomplete_order_is_invalid(string? carrier, string? shipDate, int qty)
    {
        var order = new Order("101", carrier, shipDate == null ? null : Date(shipDate), [new("A", qty)]);

        Assert.Equal([InvalidOrder], Reasons(order, DayBefore));
    }

    [Fact]
    public void Order_without_items_is_invalid()
    {
        Assert.Equal([InvalidOrder], Reasons(new Order("101", "PARCEL", Date("2026-11-23"), []), DayBefore));
    }
}
