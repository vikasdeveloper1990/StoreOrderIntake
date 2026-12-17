using StoreOrderIntake.Models.Domain;

namespace StoreOrderIntake.Models.Api;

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
