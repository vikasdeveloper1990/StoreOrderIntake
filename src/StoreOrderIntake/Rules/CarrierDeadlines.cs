using System.Globalization;
using StoreOrderIntake.Configuration;

namespace StoreOrderIntake.Rules;

/// <summary>Both values carry the store's UTC offset for that date. Use <c>.UtcDateTime</c> for UTC.</summary>
public record CarrierDeadlines(DateTimeOffset OrderCutoff, DateTimeOffset StagingDeadline)
{
    /// <summary>
    /// Deadlines are wall-clock times in the store's time zone on the ship date, so daylight saving is
    /// handled: 11:00 in Detroit is 15:00 UTC in summer and 16:00 UTC in winter.
    /// </summary>
    public static CarrierDeadlines Calculate(Carrier carrier, DateOnly shipDate, TimeZoneInfo storeTimeZone)
    {
        var pickupStart = shipDate.ToDateTime(TimeOnly.ParseExact(carrier.PickupWindow.Start, "HH:mm", CultureInfo.InvariantCulture));

        return new CarrierDeadlines(
            OrderCutoff: ToStoreTime(pickupStart.AddMinutes(-carrier.FulfillmentBufferMinutes), storeTimeZone),
            StagingDeadline: ToStoreTime(pickupStart.AddMinutes(-carrier.StagingBufferMinutes), storeTimeZone));
    }

    private static DateTimeOffset ToStoreTime(DateTime localTime, TimeZoneInfo timeZone) =>
        new(localTime, timeZone.GetUtcOffset(localTime));
}
