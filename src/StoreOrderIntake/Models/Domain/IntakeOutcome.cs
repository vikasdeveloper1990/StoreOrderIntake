namespace StoreOrderIntake.Models.Domain;

public enum IntakeOutcome
{
    Accepted,
    Rejected,
    Duplicate, // messageId already processed
    Stale,     // an equal or newer version of the order is already stored
    Invalid,   // envelope unusable (no id, version, sentAt or known type)
}
