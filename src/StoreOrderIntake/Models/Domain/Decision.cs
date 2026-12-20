namespace StoreOrderIntake.Models.Domain;

/// <summary>The result of checking an order against the rules.</summary>
public record Decision
{
    public bool Accepted { get; init; }
    public List<string> ReasonCodes { get; init; } // empty when accepted

    public Decision(bool accepted, List<string> reasonCodes)
    {
        Accepted = accepted;
        ReasonCodes = reasonCodes;
    }
}
