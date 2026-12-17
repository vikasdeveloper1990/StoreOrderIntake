using StoreOrderIntake.Models.Domain;
using StoreOrderIntake.Models.Entities;
using StoreOrderIntake.Services;
using static StoreOrderIntake.Models.Domain.ReasonCodes;
using static StoreOrderIntake.Tests.TestData;

namespace StoreOrderIntake.Tests.Services;

public class OrderIntakeServiceTests
{
    [Fact]
    public async Task Accepted_order_is_saved_and_counted()
    {
        await using var db = new TestDatabase();

        var result = await db.SendAsync(Message("m-1", "O-1", qty: 4));

        Assert.Equal(IntakeOutcome.Accepted, result.Outcome);
        Assert.Equal(OrderStatus.Accepted, (await db.OrderAsync("O-1"))!.Status);
        Assert.Equal((1, 4), await db.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Rejected_order_is_saved_with_reasons_and_takes_no_capacity()
    {
        await using var db = new TestDatabase();

        var result = await db.SendAsync(Message("m-1", "O-1", qty: 13));

        Assert.Equal(IntakeOutcome.Rejected, result.Outcome);
        Assert.Equal("NO_ITEM_CAPACITY", (await db.OrderAsync("O-1"))!.ReasonCodes);
        Assert.Equal((0, 0), await db.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Duplicate_message_is_ignored()
    {
        await using var db = new TestDatabase();

        await db.SendAsync(Message("m-1", "O-1", qty: 4));
        var duplicate = await db.SendAsync(Message("m-1", "O-1", qty: 4));

        Assert.Equal(IntakeOutcome.Duplicate, duplicate.Outcome);
        Assert.Equal((1, 4), await db.LoadAsync("101", "2026-11-23"));
        Assert.Single(await db.DecisionEventsAsync());
    }

    [Fact]
    public async Task Older_version_arriving_late_is_ignored()
    {
        await using var db = new TestDatabase();

        await db.SendAsync(Message("m-2", "O-1", version: 2, qty: 5));
        var stale = await db.SendAsync(Message("m-1", "O-1", version: 1, qty: 2));

        Assert.Equal(IntakeOutcome.Stale, stale.Outcome);
        Assert.Equal(2, (await db.OrderAsync("O-1"))!.Version);
        Assert.Equal((1, 5), await db.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Same_version_with_a_new_message_id_is_ignored()
    {
        await using var db = new TestDatabase();

        await db.SendAsync(Message("m-1", "O-1", qty: 2));
        var resent = await db.SendAsync(Message("m-1-again", "O-1", qty: 9));

        Assert.Equal(IntakeOutcome.Stale, resent.Outcome);
        Assert.Equal((1, 2), await db.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Update_for_an_order_not_seen_yet_is_applied()
    {
        await using var db = new TestDatabase();

        var result = await db.SendAsync(Message("m-2", "O-1", version: 2, qty: 5));

        Assert.Equal(IntakeOutcome.Accepted, result.Outcome);
        Assert.Equal((1, 5), await db.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Update_is_checked_without_counting_its_own_previous_version()
    {
        await using var db = new TestDatabase();

        await db.SendAsync(Message("m-1", "O-1", qty: 10));
        var update = await db.SendAsync(Message("m-2", "O-1", version: 2, qty: 12)); // 12 fits a 12-item day

        Assert.Equal(IntakeOutcome.Accepted, update.Outcome);
        Assert.Equal((1, 12), await db.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Update_to_a_new_ship_date_moves_the_load()
    {
        await using var db = new TestDatabase();

        await db.SendAsync(Message("m-1", "O-1", qty: 3, shipDate: "2026-11-23"));
        await db.SendAsync(Message("m-2", "O-1", version: 2, qty: 3, shipDate: "2026-11-24"));

        Assert.Equal((0, 0), await db.LoadAsync("101", "2026-11-23"));
        Assert.Equal((1, 3), await db.LoadAsync("101", "2026-11-24"));
    }

    [Fact]
    public async Task Update_that_no_longer_fits_rejects_the_order_and_frees_its_capacity()
    {
        await using var db = new TestDatabase();

        await db.SendAsync(Message("m-1", "O-1", qty: 2));
        var update = await db.SendAsync(Message("m-2", "O-1", version: 2, qty: 13));

        Assert.Equal([NoItemCapacity], update.ReasonCodes);
        Assert.Equal((0, 0), await db.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Rejected_order_can_be_accepted_by_a_later_update()
    {
        await using var db = new TestDatabase();

        await db.SendAsync(Message("m-1", "O-1", qty: 13));
        var update = await db.SendAsync(Message("m-2", "O-1", version: 2, qty: 2));

        Assert.Equal(IntakeOutcome.Accepted, update.Outcome);
        Assert.Equal((1, 2), await db.LoadAsync("101", "2026-11-23"));
    }

    [Theory]
    [InlineData(null, "O-1", 1, "OrderCreated")]
    [InlineData("m-1", null, 1, "OrderCreated")]
    [InlineData("m-1", "O-1", null, "OrderCreated")]
    [InlineData("m-1", "O-1", 0, "OrderCreated")]
    [InlineData("m-1", "O-1", 1, "OrderCancelled")]
    public async Task Message_without_usable_envelope_is_dropped(string? messageId, string? orderId, int? version, string type)
    {
        await using var db = new TestDatabase();
        var message = Message("m-1", "O-1");
        message.MessageId = messageId;
        message.OrderId = orderId;
        message.Version = version;
        message.Type = type;

        var result = await db.SendAsync(message);

        Assert.Equal(IntakeOutcome.Invalid, result.Outcome);
        Assert.Null(await db.OrderAsync("O-1"));
    }

    [Fact]
    public async Task Every_decision_creates_one_event()
    {
        await using var db = new TestDatabase();

        await db.SendAsync(Message("m-1", "O-1"));
        await db.SendAsync(Message("m-2", "O-2", qty: 50));

        var events = await db.DecisionEventsAsync();
        Assert.Equal(["OrderAccepted", "OrderRejected"], events.Select(e => e.EventType));
        Assert.Contains("NO_ITEM_CAPACITY", events[1].Payload);
    }

    [Fact]
    public async Task Parallel_orders_never_overbook_the_last_slots()
    {
        await using var db = new TestDatabase();

        // 30 orders race for a day with room for 3.
        var results = await Task.WhenAll(Enumerable.Range(1, 30)
            .Select(i => Task.Run(() => db.SendAsync(Message($"m-{i}", $"O-{i}")))));

        Assert.Equal(3, results.Count(r => r.Outcome == IntakeOutcome.Accepted));
        Assert.Equal((3, 3), await db.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Parallel_redeliveries_of_one_message_are_applied_once()
    {
        await using var db = new TestDatabase();

        var results = await Task.WhenAll(Enumerable.Range(1, 20)
            .Select(_ => Task.Run(() => db.SendAsync(Message("m-1", "O-1", qty: 4)))));

        Assert.Single(results, r => r.Outcome == IntakeOutcome.Accepted);
        Assert.Equal((1, 4), await db.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Parallel_versions_of_one_order_end_on_the_highest()
    {
        await using var db = new TestDatabase();

        await Task.WhenAll(Enumerable.Range(1, 10)
            .Select(v => Task.Run(() => db.SendAsync(Message($"m-{v}", "O-1", version: v, qty: v)))));

        Assert.Equal(10, (await db.OrderAsync("O-1"))!.Version);
        Assert.Equal((1, 10), await db.LoadAsync("101", "2026-11-23"));
    }
}
