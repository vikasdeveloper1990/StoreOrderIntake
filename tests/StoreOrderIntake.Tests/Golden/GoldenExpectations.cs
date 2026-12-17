using StoreOrderIntake.Infrastructure.Intake;
using static StoreOrderIntake.Domain.Decisions.ReasonCodes;
using static StoreOrderIntake.Infrastructure.Intake.IntakeOutcome;

namespace StoreOrderIntake.Tests.Golden;

/// <summary>
/// The expected outcome of every message in <c>data/order-messages.json</c>, in arrival order.
/// These were worked out by hand from the rules before the code was written (see docs/ai). The README's
/// outcome table must match this list.
/// </summary>
internal static class GoldenExpectations
{
    public static readonly (string MessageId, string OrderId, IntakeOutcome Outcome, string[] Reasons)[] Outcomes =
    [
        ("m-001", "O-1001", Accepted, []),
        ("m-001", "O-1001", Duplicate, []),
        ("m-003", "O-1003", Accepted, []),                         // v2 arrives before v1 and is applied as the snapshot
        ("m-004", "O-1003", Stale, []),                            // v1 after v2
        ("m-005", "O-1004", Accepted, []),                         // last order slot (3/3)
        ("m-006", "O-1005", Rejected, [NoOrderCapacity]),          // 4th order; items 11 <= 12 still fit
        ("m-007", "O-1006", Rejected, [PastCutoff]),               // 11:30 EST > 11:00 cutoff
        ("m-008", "O-2001", Rejected, [StoreShutOff]),             // shut-off beats "Promo surge" override
        ("m-009", "O-2002", Accepted, []),                         // 10:30 CST < 11:00 cutoff (Chicago, not Detroit)
        ("m-010", "O-1007", Rejected, [CarrierUnavailable]),       // PARCEL blackout on 11-26
        ("m-011", "O-0901", Rejected, [PastCutoff]),               // EDT: 15:30Z = 11:30 local
        ("m-012", "O-0902", Accepted, []),                         // EST: 15:30Z = 10:30 local
        ("m-013", "O-2003", Rejected, [NoItemCapacity]),           // new schedule from 11-30: 12 > 10 items
        ("m-014", "O-1008", Accepted, []),                         // Black Friday override 5/20: 15 items fit
        ("m-015", "O-9999", Rejected, [UnknownStore, InvalidOrder]), // store 999, qty 0
        ("m-016", "O-1009", Rejected, [NoOrderCapacity, NoItemCapacity]), // LASTMILE shares the 3/12 day: 4 > 3 and 14 > 12
    ];

    public static readonly (string StoreId, string ShipDate, int Orders, int Items)[] FinalLoads =
    [
        ("101", "2026-11-23", 3, 10),
        ("101", "2026-11-02", 1, 1),
        ("101", "2026-11-27", 1, 15),
        ("245", "2026-11-25", 1, 1),
    ];
}
