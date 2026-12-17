namespace StoreOrderIntake.Models.Domain;

public record IntakeResult(string? MessageId, string? OrderId, IntakeOutcome Outcome, List<string> ReasonCodes);
