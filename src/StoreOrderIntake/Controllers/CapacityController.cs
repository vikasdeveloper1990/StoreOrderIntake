using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using StoreOrderIntake.Configuration;
using StoreOrderIntake.Data;
using StoreOrderIntake.Rules;

namespace StoreOrderIntake.Controllers;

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

[ApiController]
[Route("stores/{storeId}/capacity")]
public class CapacityController(CapacityConfig config, IDbContextFactory<IntakeDbContext> dbFactory) : ControllerBase
{
    /// <summary>Resolved capacity, committed load, remaining capacity and carrier deadlines for a store and date.</summary>
    [HttpGet("{date}")]
    [ProducesResponseType<CapacityResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CapacityResponse>> Get(string storeId, DateOnly date, CancellationToken ct)
    {
        var store = config.FindStore(storeId);
        if (store == null)
            return NotFound();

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

        return new CapacityResponse(
            storeId,
            date,
            capacity.Source,
            capacity.MaxOrders,
            capacity.MaxItems,
            committedOrders,
            committedItems,
            RemainingOrders: Math.Max(0, capacity.MaxOrders - committedOrders),
            RemainingItems: Math.Max(0, capacity.MaxItems - committedItems),
            carriers);
    }
}
