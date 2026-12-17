using Microsoft.EntityFrameworkCore;
using StoreOrderIntake.Domain.Capacity;
using StoreOrderIntake.Domain.Carriers;
using StoreOrderIntake.Domain.Configuration;
using StoreOrderIntake.Infrastructure.Persistence;

namespace StoreOrderIntake.Infrastructure.Queries;

public sealed record CapacityView(
    string StoreId,
    DateOnly Date,
    string DayOfWeek,
    string TimeZone,
    CapacityLimitsView Capacity,
    LoadView Committed,
    LoadView Remaining,
    bool OverCommitted,
    IReadOnlyList<CarrierView> Carriers);

public sealed record CapacityLimitsView(int MaxOrders, int MaxItems, CapacitySource Source, string Detail);

public sealed record LoadView(int Orders, int Items);

public sealed record CarrierView(
    string CarrierCode,
    bool Available,
    string? UnavailableReason,
    LocalAndUtc PickupWindowStart,
    LocalAndUtc PickupWindowEnd,
    LocalAndUtc OrderCutoff,
    LocalAndUtc StagingDeadline);

/// <summary>The same instant, as the store's local time (with offset) and as UTC.</summary>
public sealed record LocalAndUtc(DateTimeOffset Local, DateTime Utc)
{
    public static LocalAndUtc From(DateTimeOffset value) => new(value, value.UtcDateTime);
}

public sealed class CapacityQueryService(CapacityConfig config, IDbContextFactory<IntakeDbContext> dbFactory)
{
    /// <summary>Returns null when the store is unknown.</summary>
    public async Task<CapacityView?> GetAsync(string storeId, DateOnly date, CancellationToken ct)
    {
        var store = config.FindStore(storeId);
        if (store is null) return null;

        var capacity = CapacityResolver.Resolve(store, date);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var load = await db.CommittedLoads.AsNoTracking()
            .FirstOrDefaultAsync(l => l.StoreId == storeId && l.ShipDate == date, ct);
        var committed = new LoadView(load?.Orders ?? 0, load?.Items ?? 0);

        var carriers = store.Carriers
            .Select(code => config.FindCarrier(code)!)
            .Select(carrier =>
            {
                var d = CarrierDeadlineCalculator.Compute(carrier, date, store.TimeZoneInfo);
                var blackedOut = carrier.IsBlackedOut(date);
                return new CarrierView(
                    carrier.CarrierCode,
                    Available: !blackedOut,
                    UnavailableReason: blackedOut ? "Carrier blackout date" : null,
                    LocalAndUtc.From(d.PickupStart),
                    LocalAndUtc.From(d.PickupEnd),
                    LocalAndUtc.From(d.OrderCutoff),
                    LocalAndUtc.From(d.StagingDeadline));
            })
            .ToList();

        return new CapacityView(
            storeId,
            date,
            date.DayOfWeek.ToString(),
            store.TimeZone,
            new CapacityLimitsView(capacity.MaxOrders, capacity.MaxItems, capacity.Source, capacity.Detail),
            committed,
            Remaining: new LoadView(Math.Max(0, capacity.MaxOrders - committed.Orders), Math.Max(0, capacity.MaxItems - committed.Items)),
            // For example, a shut-off added after orders were already accepted.
            OverCommitted: committed.Orders > capacity.MaxOrders || committed.Items > capacity.MaxItems,
            carriers);
    }
}
