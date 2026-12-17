namespace StoreOrderIntake.Domain.Decisions;

/// <summary>
/// Rejection reason codes. The first five come from the specification. The last two are
/// <b>extensions</b> for invalid orders (see README → Assumptions). Codes are always reported in
/// the order of <see cref="DisplayOrder"/>, so output stays deterministic.
/// </summary>
public static class ReasonCodes
{
    public const string NoOrderCapacity = "NO_ORDER_CAPACITY";
    public const string NoItemCapacity = "NO_ITEM_CAPACITY";
    public const string CarrierUnavailable = "CARRIER_UNAVAILABLE";
    public const string PastCutoff = "PAST_CUTOFF";
    public const string StoreShutOff = "STORE_SHUT_OFF";

    // Extensions: not in the spec. The product owner needs to confirm them.
    public const string UnknownStore = "UNKNOWN_STORE";
    public const string InvalidOrder = "INVALID_ORDER";

    public static readonly IReadOnlyList<string> DisplayOrder =
    [
        UnknownStore, InvalidOrder, StoreShutOff, NoOrderCapacity, NoItemCapacity, CarrierUnavailable, PastCutoff,
    ];

    public static IReadOnlyList<string> Sort(IEnumerable<string> codes) =>
        codes.Distinct().OrderBy(Rank).ToList();

    private static int Rank(string code)
    {
        for (var i = 0; i < DisplayOrder.Count; i++)
            if (DisplayOrder[i] == code) return i;
        return int.MaxValue;
    }
}
