namespace StoreOrderIntake.Models.Domain;

public record Decision(bool Accepted, List<string> ReasonCodes);
