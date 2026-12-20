namespace StoreOrderIntake.Models.Domain;

/// <summary>What happened to one OMS message.</summary>
public record IntakeResult
{
    public string? MessageId { get; init; }
    public string? OrderId { get; init; }
    public IntakeOutcome Outcome { get; init; }
    public List<string> ReasonCodes { get; init; } // filled only for rejections

    public IntakeResult(string? messageId, string? orderId, IntakeOutcome outcome, List<string> reasonCodes)
    {
        MessageId = messageId;
        OrderId = orderId;
        Outcome = outcome;
        ReasonCodes = reasonCodes;
    }
}
