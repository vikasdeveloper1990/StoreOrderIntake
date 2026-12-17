using StoreOrderIntake.Configuration;

namespace StoreOrderIntake.Rules;

public enum CapacitySource
{
    Base,
    Override,
    ShutOff,
    None, // no base schedule is effective yet
}

public record ResolvedCapacity(int MaxOrders, int MaxItems, CapacitySource Source);

public static class CapacityResolver
{
    /// <summary>Shut-off beats override, and override beats the base schedule.</summary>
    public static ResolvedCapacity Resolve(Store store, DateOnly date)
    {
        if (store.ShutOffs.Any(s => s.Date == date))
            return new ResolvedCapacity(0, 0, CapacitySource.ShutOff);

        var dateOverride = store.Overrides.FirstOrDefault(o => o.Date == date);
        if (dateOverride != null)
            return new ResolvedCapacity(dateOverride.MaxOrders, dateOverride.MaxItems, CapacitySource.Override);

        // The schedule with the latest effectiveFrom on or before the date.
        var schedule = store.BaseSchedules
            .Where(s => s.EffectiveFrom <= date)
            .OrderByDescending(s => s.EffectiveFrom)
            .FirstOrDefault();

        if (schedule == null)
            return new ResolvedCapacity(0, 0, CapacitySource.None);

        return schedule.Days.TryGetValue(date.DayOfWeek.ToString(), out var day)
            ? new ResolvedCapacity(day.MaxOrders, day.MaxItems, CapacitySource.Base)
            : new ResolvedCapacity(0, 0, CapacitySource.Base);
    }
}
