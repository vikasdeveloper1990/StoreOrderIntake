namespace StoreOrderIntake.Models.Api;

/// <summary>One carrier's deadlines for the date, in the store's local time and in UTC.</summary>
public record CarrierDeadlineResponse
{
    public required string Carrier { get; init; }
    public required bool Available { get; init; } // false on the carrier's blackout dates
    public required DateTimeOffset OrderCutoffLocal { get; init; }
    public required DateTime OrderCutoffUtc { get; init; }
    public required DateTimeOffset StagingDeadlineLocal { get; init; }
    public required DateTime StagingDeadlineUtc { get; init; }
}
