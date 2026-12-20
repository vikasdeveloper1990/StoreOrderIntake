using StoreOrderIntake.Models.Domain;

namespace StoreOrderIntake.Models.Api;

/// <summary>Response of GET /stores/{storeId}/capacity/{date}.</summary>
public record CapacityResponse
{
    public required string StoreId { get; init; }
    public required DateOnly Date { get; init; }
    public required CapacitySource CapacitySource { get; init; }
    public required int MaxOrders { get; init; }
    public required int MaxItems { get; init; }
    public required int CommittedOrders { get; init; }
    public required int CommittedItems { get; init; }
    public required int RemainingOrders { get; init; }
    public required int RemainingItems { get; init; }
    public required List<CarrierDeadlineResponse> Carriers { get; init; }
}
