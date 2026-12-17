namespace StoreOrderIntake.Models.Domain;

public record ResolvedCapacity(int MaxOrders, int MaxItems, CapacitySource Source);
