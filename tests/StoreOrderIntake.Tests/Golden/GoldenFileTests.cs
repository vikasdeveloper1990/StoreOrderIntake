using Microsoft.EntityFrameworkCore;
using StoreOrderIntake.Infrastructure.Intake;
using StoreOrderIntake.Infrastructure.Messaging;
using StoreOrderIntake.Tests.Intake;

namespace StoreOrderIntake.Tests.Golden;

/// <summary>Replays the provided OMS file through the real processor, in arrival order.</summary>
public class GoldenFileTests
{
    [Fact]
    public async Task Every_provided_message_has_the_expected_outcome()
    {
        await using var h = await IntakeHarness.CreateAsync();
        var messages = OmsMessageParser.ParseArray(await File.ReadAllTextAsync(TestData.DataPath("order-messages.json")));

        var results = new List<IntakeResult>();
        foreach (var (_, message, error) in messages)
        {
            Assert.Null(error);
            results.Add(await h.SendAsync(message!));
        }

        var actual = results.Select(r => (r.MessageId, r.OrderId, r.Outcome, string.Join(",", r.ReasonCodes))).ToList();
        var expected = GoldenExpectations.Outcomes.Select(e => ((string?)e.MessageId, (string?)e.OrderId, e.Outcome, string.Join(",", e.Reasons))).ToList();
        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task Committed_load_after_the_replay_matches()
    {
        await using var h = await IntakeHarness.CreateAsync();
        foreach (var (_, message, _) in OmsMessageParser.ParseArray(await File.ReadAllTextAsync(TestData.DataPath("order-messages.json"))))
            await h.SendAsync(message!);

        await using var db = await h.Factory.CreateDbContextAsync();
        var loads = (await db.CommittedLoads.AsNoTracking().ToListAsync())
            .Where(l => l.Orders > 0)
            .Select(l => (l.StoreId, l.ShipDate.ToString("yyyy-MM-dd"), l.Orders, l.Items))
            .OrderBy(l => l.StoreId).ThenBy(l => l.Item2)
            .ToList();

        Assert.Equal(GoldenExpectations.FinalLoads.OrderBy(l => l.StoreId).ThenBy(l => l.ShipDate).ToList(), loads);
    }

    [Fact]
    public async Task Replaying_the_whole_feed_twice_changes_nothing()
    {
        await using var h = await IntakeHarness.CreateAsync();
        var messages = OmsMessageParser.ParseArray(await File.ReadAllTextAsync(TestData.DataPath("order-messages.json")));
        foreach (var (_, m, _) in messages) await h.SendAsync(m!);

        var second = new List<IntakeResult>();
        foreach (var (_, m, _) in messages) second.Add(await h.SendAsync(m!));

        Assert.All(second, r => Assert.Equal(IntakeOutcome.Duplicate, r.Outcome));
        Assert.Equal((3, 10), await h.LoadAsync("101", "2026-11-23"));
    }
}
