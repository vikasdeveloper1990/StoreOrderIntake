namespace StoreOrderIntake.Models.Api;

public record CarrierDeadlineResponse(
    string Carrier,
    bool Available,
    DateTimeOffset OrderCutoffLocal,
    DateTime OrderCutoffUtc,
    DateTimeOffset StagingDeadlineLocal,
    DateTime StagingDeadlineUtc);
