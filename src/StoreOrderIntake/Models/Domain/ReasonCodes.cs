namespace StoreOrderIntake.Models.Domain;

public static class ReasonCodes
{
    public const string NoOrderCapacity = "NO_ORDER_CAPACITY";
    public const string NoItemCapacity = "NO_ITEM_CAPACITY";
    public const string CarrierUnavailable = "CARRIER_UNAVAILABLE";
    public const string PastCutoff = "PAST_CUTOFF";
    public const string StoreShutOff = "STORE_SHUT_OFF";

    // Not in the spec: used for orders that can't be evaluated (see README assumptions).
    public const string UnknownStore = "UNKNOWN_STORE";
    public const string InvalidOrder = "INVALID_ORDER";
}
