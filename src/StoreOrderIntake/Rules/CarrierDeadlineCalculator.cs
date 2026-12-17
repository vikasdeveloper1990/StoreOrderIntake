using System.Globalization;
using StoreOrderIntake.Models.Config;
using StoreOrderIntake.Models.Domain;

namespace StoreOrderIntake.Rules;

public static class CarrierDeadlineCalculator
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
