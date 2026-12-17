namespace StoreOrderIntake.Models.Domain;

/// <summary>Both values carry the store's UTC offset for that date. Use <c>.UtcDateTime</c> for UTC.</summary>
public record CarrierDeadlines(DateTimeOffset OrderCutoff, DateTimeOffset StagingDeadline);
