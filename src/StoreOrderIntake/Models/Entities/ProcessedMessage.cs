namespace StoreOrderIntake.Models.Entities;

/// <summary>Every messageId we have handled. Lets us ignore redeliveries.</summary>
public class ProcessedMessage
{
    public string MessageId { get; set; } = "";
    public string OrderId { get; set; } = "";
    public string Outcome { get; set; } = "";
    public DateTimeOffset ProcessedAt { get; set; }
}
