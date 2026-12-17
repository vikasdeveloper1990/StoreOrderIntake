using StoreOrderIntake.Configuration;

namespace StoreOrderIntake.Rules;

public static class ReasonCodes
{
    public const string NoOrderCapacity = "NO_ORDER_CAPACITY";
    public const string NoItemCapacity = "NO_ITEM_CAPACITY";
    public const string CarrierUnavailable = "CARRIER_UNAVAILABLE";
    public const string PastCutoff = "PAST_CUTOFF";
    public const string StoreShutOff = "STORE_SHUT_OFF";

    // Not in the spec: used for orders that can't be evaluated (see README assumptions).
    public const string UnknownStore = "UNKNOWN_STORE";
    public const string InvalidOrder = "INVALID_ORDER";
}

public record OrderLine(string? Sku, int Qty);

public record Order(string? StoreId, string? Carrier, DateOnly? ShipDate, List<OrderLine> Items)
{
    public int ItemCount => Items.Sum(i => i.Qty);
}

public record Decision(bool Accepted, List<string> ReasonCodes);

/// <summary>
/// Decides whether a store can take an order. It has no database access and doesn't read the clock:
/// "now" is the message's sentAt, and the store's committed load is passed in.
/// </summary>
public class OrderEvaluator(CapacityConfig config)
{
    public Decision Evaluate(Order order, DateTimeOffset sentAt, int committedOrders, int committedItems)
    {
        var reasons = new List<string>();

        var store = config.FindStore(order.StoreId);
        if (store == null)
            reasons.Add(ReasonCodes.UnknownStore);
        if (!IsWellFormed(order))
            reasons.Add(ReasonCodes.InvalidOrder);
        if (reasons.Count > 0)
            return new Decision(false, reasons);

        var shipDate = order.ShipDate!.Value;

        // Capacity is shared by all carriers. A shut-off is the reason capacity is zero, so it is
        // reported on its own instead of adding the two capacity codes it causes.
        var capacity = CapacityResolver.Resolve(store!, shipDate);
        if (capacity.Source == CapacitySource.ShutOff)
        {
            reasons.Add(ReasonCodes.StoreShutOff);
        }
        else
        {
            if (committedOrders + 1 > capacity.MaxOrders)
                reasons.Add(ReasonCodes.NoOrderCapacity);
            if (committedItems + order.ItemCount > capacity.MaxItems)
                reasons.Add(ReasonCodes.NoItemCapacity);
        }

        var carrier = config.FindCarrier(order.Carrier);
        if (carrier == null || !store!.Carriers.Contains(carrier.CarrierCode) || carrier.BlackoutDates.Contains(shipDate))
            reasons.Add(ReasonCodes.CarrierUnavailable);

        // Exactly at the cutoff is still on time.
        if (carrier != null && sentAt > CarrierDeadlines.Calculate(carrier, shipDate, store!.GetTimeZone()).OrderCutoff)
            reasons.Add(ReasonCodes.PastCutoff);

        return new Decision(reasons.Count == 0, reasons);
    }

    private static bool IsWellFormed(Order order) =>
        !string.IsNullOrWhiteSpace(order.Carrier)
        && order.ShipDate != null
        && order.Items.Count > 0
        && order.Items.All(i => i.Qty > 0 && !string.IsNullOrWhiteSpace(i.Sku));
}
