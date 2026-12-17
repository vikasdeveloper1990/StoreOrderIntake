using StoreOrderIntake.Infrastructure.Intake;
using StoreOrderIntake.Infrastructure.Messaging;
using StoreOrderIntake.Infrastructure.Persistence;
using StoreOrderIntake.Infrastructure.Publishing;
using static StoreOrderIntake.Domain.Decisions.ReasonCodes;
using static StoreOrderIntake.Tests.Intake.IntakeHarness;

namespace StoreOrderIntake.Tests.Intake;

public class IntakeProcessorTests
{
    [Fact]
    public async Task Duplicate_message_is_ignored_and_load_counted_once()
    {
        await using var h = await CreateAsync();

        var first = await h.SendAsync(Msg("m-1", "O-1", qty: 4));
        var again = await h.SendAsync(Msg("m-1", "O-1", qty: 4));

        Assert.Equal(IntakeOutcome.Accepted, first.Outcome);
        Assert.Equal(IntakeOutcome.Duplicate, again.Outcome);
        Assert.Equal((1, 4), await h.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Older_version_arriving_after_newer_is_stale()
    {
        await using var h = await CreateAsync();

        await h.SendAsync(Msg("m-2", "O-1", version: 2, qty: 5));
        var stale = await h.SendAsync(Msg("m-1", "O-1", version: 1, qty: 2));

        Assert.Equal(IntakeOutcome.Stale, stale.Outcome);
        Assert.Equal((1, 5), await h.LoadAsync("101", "2026-11-23"));
        Assert.Equal(2, (await h.OrderAsync("O-1"))!.Version);
    }

    [Fact]
    public async Task Update_for_unseen_order_is_applied_as_the_current_snapshot()
    {
        await using var h = await CreateAsync();

        var result = await h.SendAsync(Msg("m-2", "O-1", version: 2, qty: 5));

        Assert.Equal(IntakeOutcome.Accepted, result.Outcome);
        Assert.NotNull(result.Note);
        Assert.Equal(OrderStatus.Accepted, (await h.OrderAsync("O-1"))!.Status);
    }

    [Fact]
    public async Task Same_version_with_new_message_id_is_stale()
    {
        await using var h = await CreateAsync();

        await h.SendAsync(Msg("m-1", "O-1", qty: 2));
        var resend = await h.SendAsync(Msg("m-1b", "O-1", qty: 9));

        Assert.Equal(IntakeOutcome.Stale, resend.Outcome);
        Assert.Equal((1, 2), await h.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Update_to_accepted_order_is_judged_without_its_own_previous_load()
    {
        await using var h = await CreateAsync();

        await h.SendAsync(Msg("m-1", "O-1", qty: 10));                     // 1 / 10 of 3 / 12
        var update = await h.SendAsync(Msg("m-2", "O-1", version: 2, qty: 12)); // would be 22 if the old 10 were counted

        Assert.Equal(IntakeOutcome.Accepted, update.Outcome);
        Assert.Equal((1, 12), await h.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Update_moving_ship_date_releases_old_bucket_and_reserves_new()
    {
        await using var h = await CreateAsync();

        await h.SendAsync(Msg("m-1", "O-1", qty: 3, shipDate: "2026-11-23"));
        await h.SendAsync(Msg("m-2", "O-1", version: 2, qty: 3, shipDate: "2026-11-24"));

        Assert.Equal((0, 0), await h.LoadAsync("101", "2026-11-23"));
        Assert.Equal((1, 3), await h.LoadAsync("101", "2026-11-24"));
    }

    [Fact]
    public async Task Update_that_no_longer_fits_rejects_the_order_and_releases_its_capacity()
    {
        await using var h = await CreateAsync();

        await h.SendAsync(Msg("m-1", "O-1", qty: 2));
        var update = await h.SendAsync(Msg("m-2", "O-1", version: 2, qty: 13));

        Assert.Equal(IntakeOutcome.Rejected, update.Outcome);
        Assert.Equal([NoItemCapacity], update.ReasonCodes);
        Assert.Equal((0, 0), await h.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Rejected_order_does_not_consume_capacity()
    {
        await using var h = await CreateAsync();

        var result = await h.SendAsync(Msg("m-1", "O-1", qty: 13));

        Assert.Equal(IntakeOutcome.Rejected, result.Outcome);
        Assert.Equal((0, 0), await h.LoadAsync("101", "2026-11-23"));
        Assert.Equal(OrderStatus.Rejected, (await h.OrderAsync("O-1"))!.Status);
    }

    [Fact]
    public async Task Message_with_unusable_envelope_is_dead_lettered_without_state_change()
    {
        await using var h = await CreateAsync();

        var result = await h.SendAsync(new OmsMessage { MessageId = "m-x", OrderId = "O-x", Type = "OrderCreated", SentAt = DateTimeOffset.UtcNow });

        Assert.Equal(IntakeOutcome.DeadLettered, result.Outcome);
        Assert.Null(await h.OrderAsync("O-x"));
    }

    [Fact]
    public async Task Each_decision_publishes_exactly_one_event_and_duplicates_publish_none()
    {
        await using var h = await CreateAsync();

        await h.SendAsync(Msg("m-1", "O-1", qty: 1));
        await h.SendAsync(Msg("m-1", "O-1", qty: 1));          // duplicate
        await h.SendAsync(Msg("m-2", "O-2", qty: 50));         // rejected
        await h.Dispatcher.DispatchPendingAsync(CancellationToken.None);
        await h.Dispatcher.DispatchPendingAsync(CancellationToken.None); // second run publishes nothing new

        var events = h.Bus.Snapshot();
        Assert.Equal(2, events.Count);
        Assert.Equal(DecisionEvent.OrderAccepted, events[0].EventType);
        Assert.Equal(DecisionEvent.OrderRejected, events[1].EventType);
        Assert.Equal([NoItemCapacity], events[1].ReasonCodes);
    }

    [Fact]
    public async Task Concurrent_orders_for_the_last_slots_never_overbook()
    {
        await using var h = await CreateAsync();

        // 30 distinct orders race for a 3-order / 12-item day.
        var results = await Task.WhenAll(Enumerable.Range(1, 30)
            .Select(i => Task.Run(() => h.SendAsync(Msg($"m-{i}", $"O-{i}", qty: 1)))));

        Assert.Equal(3, results.Count(r => r.Outcome == IntakeOutcome.Accepted));
        Assert.Equal(27, results.Count(r => r.Outcome == IntakeOutcome.Rejected));
        Assert.All(results.Where(r => r.Outcome == IntakeOutcome.Rejected), r => Assert.Equal([NoOrderCapacity], r.ReasonCodes));
        Assert.Equal((3, 3), await h.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Concurrent_redeliveries_of_the_same_message_apply_once()
    {
        await using var h = await CreateAsync();

        var results = await Task.WhenAll(Enumerable.Range(1, 20)
            .Select(_ => Task.Run(() => h.SendAsync(Msg("m-1", "O-1", qty: 4)))));

        Assert.Single(results, r => r.Outcome == IntakeOutcome.Accepted);
        Assert.Equal(19, results.Count(r => r.Outcome == IntakeOutcome.Duplicate));
        Assert.Equal((1, 4), await h.LoadAsync("101", "2026-11-23"));
    }

    [Fact]
    public async Task Concurrent_versions_of_one_order_converge_on_the_highest()
    {
        await using var h = await CreateAsync();

        await Task.WhenAll(Enumerable.Range(1, 10)
            .Select(v => Task.Run(() => h.SendAsync(Msg($"m-{v}", "O-1", version: v, qty: v)))));

        var order = await h.OrderAsync("O-1");
        Assert.Equal(10, order!.Version);
        Assert.Equal((1, 10), await h.LoadAsync("101", "2026-11-23"));
    }
}
