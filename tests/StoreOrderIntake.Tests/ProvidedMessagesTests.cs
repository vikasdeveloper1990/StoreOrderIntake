using StoreOrderIntake.Models.Domain;
using StoreOrderIntake.Services;
using StoreOrderIntake.Tests.Services;
using static StoreOrderIntake.Models.Domain.IntakeOutcome;
using static StoreOrderIntake.Models.Domain.ReasonCodes;

namespace StoreOrderIntake.Tests;

/// <summary>Replays data/order-messages.json in arrival order. The README outcome table comes from this test.</summary>
public class ProvidedMessagesTests
{
    public static readonly (string MessageId, IntakeOutcome Outcome, string[] Reasons)[] Expected =
    [
        ("m-001", Accepted, []),
        ("m-001", Duplicate, []),
        ("m-003", Accepted, []),                                 // v2 before v1
        ("m-004", Stale, []),                                    // v1 after v2
        ("m-005", Accepted, []),                                 // last of 3 order slots
        ("m-006", Rejected, [NoOrderCapacity]),
        ("m-007", Rejected, [PastCutoff]),
        ("m-008", Rejected, [StoreShutOff]),                     // shut-off beats override
        ("m-009", Accepted, []),                                 // 10:30 Chicago time
        ("m-010", Rejected, [CarrierUnavailable]),               // PARCEL blackout
        ("m-011", Rejected, [PastCutoff]),                       // EDT
        ("m-012", Accepted, []),                                 // EST
        ("m-013", Rejected, [NoItemCapacity]),                   // new schedule from 11-30
        ("m-014", Accepted, []),                                 // Black Friday override
        ("m-015", Rejected, [UnknownStore, InvalidOrder]),
        ("m-016", Rejected, [NoOrderCapacity, NoItemCapacity]),  // capacity shared across carriers
    ];

    [Fact]
    public async Task Every_message_has_the_expected_outcome_and_final_load()
    {
        await using var db = new TestDatabase();

        var results = new List<IntakeResult>();
        foreach (var message in TestData.ProvidedMessages())
            results.Add(await db.SendAsync(message));

        Assert.Equal(
            Expected.Select(e => $"{e.MessageId} {e.Outcome} {string.Join(",", e.Reasons)}"),
            results.Select(r => $"{r.MessageId} {r.Outcome} {string.Join(",", r.ReasonCodes)}"));

        Assert.Equal((3, 10), await db.LoadAsync("101", "2026-11-23"));
        Assert.Equal((1, 1), await db.LoadAsync("101", "2026-11-02"));
        Assert.Equal((1, 15), await db.LoadAsync("101", "2026-11-27"));
        Assert.Equal((1, 1), await db.LoadAsync("245", "2026-11-25"));
        Assert.Equal(14, (await db.DecisionEventsAsync()).Count);
    }

    [Fact]
    public async Task Replaying_the_whole_feed_again_changes_nothing()
    {
        await using var db = new TestDatabase();
        var messages = TestData.ProvidedMessages();
        foreach (var message in messages)
            await db.SendAsync(message);

        foreach (var message in messages)
            Assert.Equal(Duplicate, (await db.SendAsync(message)).Outcome);

        Assert.Equal((3, 10), await db.LoadAsync("101", "2026-11-23"));
    }
}
