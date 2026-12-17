namespace StoreOrderIntake.Models.Messages;

/// <summary>
/// A message from OMS. The fields are nullable so a message with missing data can still be read and
/// reported instead of failing to deserialize.
/// </summary>
public class OmsMessage
{
    public string? MessageId { get; set; }
    public string? Type { get; set; }
    public string? OrderId { get; set; }
    public int? Version { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public OmsPayload? Payload { get; set; }
}
