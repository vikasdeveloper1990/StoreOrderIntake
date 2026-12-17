namespace StoreOrderIntake.Models.Entities;

/// <summary>Outbox: a decision event saved with the decision, then published by <c>OutboxWorker</c>.</summary>
public class DecisionEvent
{
    public long Id { get; set; }
    public string OrderId { get; set; } = "";
    public string EventType { get; set; } = ""; // OrderAccepted / OrderRejected
    public string Payload { get; set; } = "";   // JSON sent to OMS
    public DateTimeOffset? PublishedAt { get; set; }
}
