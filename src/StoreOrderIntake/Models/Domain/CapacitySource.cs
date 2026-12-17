namespace StoreOrderIntake.Models.Domain;

public enum CapacitySource
{
    Base,
    Override,
    ShutOff,
    None, // no base schedule is effective yet
}
