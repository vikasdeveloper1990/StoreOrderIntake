namespace StoreOrderIntake.Models.Domain;

/// <summary>Both values carry the store's UTC offset for that date. Use <c>.UtcDateTime</c> for UTC.</summary>
public record CarrierDeadlines
{
    public DateTimeOffset OrderCutoff { get; init; }     // orders sent after this are PAST_CUTOFF
    public DateTimeOffset StagingDeadline { get; init; } // the order must be staged for pickup by this time

    public CarrierDeadlines(DateTimeOffset orderCutoff, DateTimeOffset stagingDeadline)
    {
        OrderCutoff = orderCutoff;
        StagingDeadline = stagingDeadline;
    }
}
