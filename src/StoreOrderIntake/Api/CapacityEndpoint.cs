using Microsoft.EntityFrameworkCore;
using StoreOrderIntake.Configuration;
using StoreOrderIntake.Data;
using StoreOrderIntake.Rules;

namespace StoreOrderIntake.Api;

public record CapacityResponse(
    string StoreId,
    DateOnly Date,
    CapacitySource CapacitySource,
    int MaxOrders,
    int MaxItems,
    int CommittedOrders,
    int CommittedItems,
    int RemainingOrders,
    int RemainingItems,
    List<CarrierDeadlineResponse> Carriers);

public record CarrierDeadlineResponse(
    string Carrier,
    bool Available,
    DateTimeOffset OrderCutoffLocal,
    DateTime OrderCutoffUtc,
    DateTimeOffset StagingDeadlineLocal,
    DateTime StagingDeadlineUtc);

public static class CapacityEndpoint
{
    /// <summary>GET /stores/{storeId}/capacity/{date}</summary>
    public static async Task<IResult> GetCapacity(
        string storeId, DateOnly date, CapacityConfig config, IDbContextFactory<IntakeDbContext> dbFactory, CancellationToken ct)
    {
        var store = config.FindStore(storeId);
        if (store == null)
            return Results.NotFound();

        var capacity = CapacityResolver.Resolve(store, date);

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var load = await db.CommittedLoads.FindAsync([storeId, date], ct);
        var committedOrders = load?.Orders ?? 0;
        var committedItems = load?.Items ?? 0;

        var carriers = store.Carriers
            .Select(code => config.FindCarrier(code))
            .OfType<Carrier>()
            .Select(carrier =>
            {
                var deadlines = CarrierDeadlines.Calculate(carrier, date, store.GetTimeZone());
                return new CarrierDeadlineResponse(
                    carrier.CarrierCode,
                    Available: !carrier.BlackoutDates.Contains(date),
                    deadlines.OrderCutoff,
                    deadlines.OrderCutoff.UtcDateTime,
                    deadlines.StagingDeadline,
                    deadlines.StagingDeadline.UtcDateTime);
            })
            .ToList();

        return Results.Ok(new CapacityResponse(
            storeId,
            date,
            capacity.Source,
            capacity.MaxOrders,
            capacity.MaxItems,
            committedOrders,
            committedItems,
            RemainingOrders: Math.Max(0, capacity.MaxOrders - committedOrders),
            RemainingItems: Math.Max(0, capacity.MaxItems - committedItems),
            carriers));
    }
}
