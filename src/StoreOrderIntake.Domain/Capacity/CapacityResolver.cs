using System.Globalization;
using StoreOrderIntake.Domain.Configuration;

namespace StoreOrderIntake.Domain.Capacity;

public enum CapacitySource
{
    /// <summary>No base schedule is effective on or before the date, so capacity is zero.</summary>
    None,
    Base,
    Override,
    ShutOff,
}

public sealed record ResolvedCapacity(int MaxOrders, int MaxItems, CapacitySource Source, string Detail);

public static class CapacityResolver
{
    /// <summary>
    /// Precedence: shut-off (zero) &gt; date override &gt; base schedule with the latest
    /// <c>effectiveFrom</c> on or before <paramref name="date"/>.
    /// </summary>
    public static ResolvedCapacity Resolve(StoreConfig store, DateOnly date)
    {
        var shutOff = store.ShutOffs.FirstOrDefault(s => s.Date == date);
        if (shutOff is not null)
            return new(0, 0, CapacitySource.ShutOff, shutOff.Reason ?? "Store shut off");

        var @override = store.Overrides.FirstOrDefault(o => o.Date == date);
        if (@override is not null)
            return new(@override.MaxOrders, @override.MaxItems, CapacitySource.Override, @override.Reason ?? "Date override");

        var schedule = store.BaseSchedules
            .Where(s => s.EffectiveFrom <= date)
            .MaxBy(s => s.EffectiveFrom);

        if (schedule is null)
            return new(0, 0, CapacitySource.None, "No base schedule effective on this date");

        var limit = schedule.For(date.DayOfWeek);
        return new(limit.MaxOrders, limit.MaxItems, CapacitySource.Base,
            $"Base schedule effective {schedule.EffectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} ({date.DayOfWeek})");
    }
}
