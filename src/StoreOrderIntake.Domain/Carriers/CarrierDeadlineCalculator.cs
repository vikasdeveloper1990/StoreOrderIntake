using StoreOrderIntake.Domain.Configuration;

namespace StoreOrderIntake.Domain.Carriers;

/// <summary>All values carry the store's local UTC offset for that ship date. Use <c>.UtcDateTime</c> for UTC.</summary>
public sealed record CarrierDeadlines(
    string CarrierCode,
    DateTimeOffset PickupStart,
    DateTimeOffset PickupEnd,
    DateTimeOffset OrderCutoff,
    DateTimeOffset StagingDeadline);

public static class CarrierDeadlineCalculator
{
    public static CarrierDeadlines Compute(CarrierConfig carrier, DateOnly shipDate, TimeZoneInfo storeTimeZone)
    {
        var pickupStartLocal = shipDate.ToDateTime(carrier.PickupWindow.Start, DateTimeKind.Unspecified);
        var pickupEndLocal = shipDate.ToDateTime(carrier.PickupWindow.End, DateTimeKind.Unspecified);

        return new CarrierDeadlines(
            carrier.CarrierCode,
            PickupStart: ToStoreTime(pickupStartLocal, storeTimeZone),
            PickupEnd: ToStoreTime(pickupEndLocal, storeTimeZone),
            OrderCutoff: ToStoreTime(pickupStartLocal.AddMinutes(-carrier.FulfillmentBufferMinutes), storeTimeZone),
            StagingDeadline: ToStoreTime(pickupStartLocal.AddMinutes(-carrier.StagingBufferMinutes), storeTimeZone));
    }

    /// <summary>
    /// Attaches the zone's offset for that wall-clock time, so DST is handled. The buffer is subtracted
    /// in local wall-clock time first, so "11:00 local" stays 11:00 even on a DST changeover day.
    /// A time that falls in a DST gap is moved forward past the gap. For an ambiguous time (fall back),
    /// the first (daylight) occurrence is used. Pickup windows are midday, so neither happens with real data.
    /// </summary>
    internal static DateTimeOffset ToStoreTime(DateTime local, TimeZoneInfo tz)
    {
        if (tz.IsInvalidTime(local))
            local = local.AddHours(1);

        var offset = tz.IsAmbiguousTime(local)
            ? tz.GetAmbiguousTimeOffsets(local).Max()
            : tz.GetUtcOffset(local);

        return new DateTimeOffset(local, offset);
    }
}
