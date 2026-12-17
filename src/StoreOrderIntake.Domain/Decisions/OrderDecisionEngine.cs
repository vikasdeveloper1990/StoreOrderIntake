using StoreOrderIntake.Domain.Capacity;
using StoreOrderIntake.Domain.Carriers;
using StoreOrderIntake.Domain.Configuration;

namespace StoreOrderIntake.Domain.Decisions;

public sealed record OrderLine(string? Sku, int Qty);

/// <summary>A full snapshot of an order version, as OMS sent it.</summary>
public sealed record OrderRequest(
    string OrderId,
    int Version,
    string? StoreId,
    string? Carrier,
    DateOnly? ShipDate,
    IReadOnlyList<OrderLine> Items)
{
    public int ItemCount => Items.Sum(i => i.Qty);
}

/// <summary>Committed load for a store and date, <b>excluding</b> the order being decided.</summary>
public sealed record Load(int Orders, int Items)
{
    public static readonly Load Empty = new(0, 0);
}

public sealed record Decision(bool Accepted, IReadOnlyList<string> ReasonCodes)
{
    public static Decision Accept() => new(true, []);
    public static Decision Reject(IEnumerable<string> codes) => new(false, Decisions.ReasonCodes.Sort(codes));
}

/// <summary>
/// Pure decision function: same inputs, same output. It reads no clock (now = message <c>sentAt</c>)
/// and does no I/O. Committed load is passed in, so the caller owns atomicity.
/// </summary>
public sealed class OrderDecisionEngine(CapacityConfig config)
{
    public CapacityConfig Config { get; } = config;

    public Decision Decide(OrderRequest order, DateTimeOffset now, Load committed)
    {
        // 1. Validation. Without a valid store, date and items, the business rules can't be evaluated.
        var invalid = Validate(order, out var store);
        if (invalid.Count > 0)
            return Decision.Reject(invalid);

        var shipDate = order.ShipDate!.Value;
        var reasons = new List<string>();

        // 2. Capacity, shared across carriers. A shut-off is the root cause of zero capacity, so the
        //    derived capacity codes are not added on top of it (see README → Assumptions).
        var capacity = CapacityResolver.Resolve(store!, shipDate);
        if (capacity.Source == CapacitySource.ShutOff)
        {
            reasons.Add(ReasonCodes.StoreShutOff);
        }
        else
        {
            if (committed.Orders + 1 > capacity.MaxOrders) reasons.Add(ReasonCodes.NoOrderCapacity);
            if (committed.Items + order.ItemCount > capacity.MaxItems) reasons.Add(ReasonCodes.NoItemCapacity);
        }

        // 3. Carrier: assigned to this store and not blacked out on the ship date.
        var carrier = Config.FindCarrier(order.Carrier);
        if (carrier is null || !store!.HasCarrier(order.Carrier) || carrier.IsBlackedOut(shipDate))
            reasons.Add(ReasonCodes.CarrierUnavailable);

        // 4. Cutoff in the store's local time. Exactly at the cutoff is still on time.
        if (carrier is not null)
        {
            var deadlines = CarrierDeadlineCalculator.Compute(carrier, shipDate, store!.TimeZoneInfo);
            if (now > deadlines.OrderCutoff) reasons.Add(ReasonCodes.PastCutoff);
        }

        return reasons.Count == 0 ? Decision.Accept() : Decision.Reject(reasons);
    }

    private List<string> Validate(OrderRequest order, out StoreConfig? store)
    {
        var codes = new List<string>();

        store = Config.FindStore(order.StoreId);
        if (store is null) codes.Add(ReasonCodes.UnknownStore);

        var badPayload = string.IsNullOrWhiteSpace(order.Carrier)
                         || order.ShipDate is null
                         || order.Items.Count == 0
                         || order.Items.Any(i => i.Qty <= 0 || string.IsNullOrWhiteSpace(i.Sku));
        if (badPayload) codes.Add(ReasonCodes.InvalidOrder);

        return codes;
    }
}
