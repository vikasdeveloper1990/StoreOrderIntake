using StoreOrderIntake.Models.Api;

namespace StoreOrderIntake.Services;

public interface ICapacityService
{
    /// <summary>Capacity, committed load and carrier deadlines for a store and date, or null if the store is unknown.</summary>
    Task<CapacityResponse?> GetCapacityAsync(string storeId, DateOnly date, CancellationToken ct = default);
}
