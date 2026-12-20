using Microsoft.EntityFrameworkCore;
using StoreOrderIntake.Data;
using StoreOrderIntake.Models.Api;
using StoreOrderIntake.Models.Config;
using StoreOrderIntake.Rules;

namespace StoreOrderIntake.Services;

public class CapacityService(CapacityConfig config, IDbContextFactory<IntakeDbContext> dbFactory) : ICapacityService
{
    public async Task<CapacityResponse?> GetCapacityAsync(string storeId, DateOnly date, CancellationToken ct = default)
    {
        var store = config.FindStore(storeId);
        if (store == null)
            return null;

        var capacity = CapacityResolver.Resolve(store, date);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var storeComittedLoads = await db.CommittedLoads.FindAsync([storeId, date], ct);
        var committedOrders = storeComittedLoads?.Orders ?? 0;
        var committedItems = storeComittedLoads?.Items ?? 0;

        var carriers = store.Carriers
            .Select(code => config.FindCarrier(code))
            .OfType<Carrier>()
            .Select(carrier =>
            {
                var deadlines = CarrierDeadlineCalculator.Calculate(carrier, date, store.GetTimeZone());
                return new CarrierDeadlineResponse
                {
                    Carrier = carrier.CarrierCode,
                    Available = !carrier.BlackoutDates.Contains(date),
                    OrderCutoffLocal = deadlines.OrderCutoff,
                    OrderCutoffUtc = deadlines.OrderCutoff.UtcDateTime,
                    StagingDeadlineLocal = deadlines.StagingDeadline,
                    StagingDeadlineUtc = deadlines.StagingDeadline.UtcDateTime,
                };
            })
            .ToList();

        return new CapacityResponse
        {
            StoreId = storeId,
            Date = date,
            CapacitySource = capacity.Source,
            MaxOrders = capacity.MaxOrders,
            MaxItems = capacity.MaxItems,
            CommittedOrders = committedOrders,
            CommittedItems = committedItems,
            RemainingOrders = Math.Max(0, capacity.MaxOrders - committedOrders),
            RemainingItems = Math.Max(0, capacity.MaxItems - committedItems),
            Carriers = carriers,
        };
    }
}
