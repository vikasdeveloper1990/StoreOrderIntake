using Microsoft.AspNetCore.Mvc;
using StoreOrderIntake.Models.Api;
using StoreOrderIntake.Services;

namespace StoreOrderIntake.Controllers;

[ApiController]
[Route("stores/{storeId}/capacity")]
public class CapacityController(ICapacityService capacityService) : ControllerBase
{
    /// <summary>Resolved capacity, committed load, remaining capacity and carrier deadlines for a store and date.</summary>
    [HttpGet("{date}")]
    [ProducesResponseType<CapacityResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CapacityResponse>> Get(string storeId, DateOnly date, CancellationToken ct)
    {
        var capacity = await capacityService.GetCapacityAsync(storeId, date, ct);
        return capacity == null ? NotFound() : capacity;
    }
}
