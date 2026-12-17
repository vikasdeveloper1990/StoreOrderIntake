namespace StoreOrderIntake.Infrastructure.Persistence;

public enum OrderStatus
{
    Accepted,
    Rejected,
}

/// <summary>The latest known version of an order and the decision made for it.</summary>
public sealed class OrderRecord
{
    public required string OrderId { get; set; }
    public int Version { get; set; }
    public string? StoreId { get; set; }
    public string? Carrier { get; set; }
    public DateOnly? ShipDate { get; set; }
    public int ItemCount { get; set; }
    public string ItemsJson { get; set; } = "[]";
    public OrderStatus Status { get; set; }
    public string ReasonCodes { get; set; } = "";
    public required string LastMessageId { get; set; }

    /// <summary>The <c>sentAt</c> of the message that produced this decision.</summary>
    public DateTimeOffset DecidedAt { get; set; }
}

/// <summary>Accepted orders and items per store and ship date. It is the single counter that enforces capacity.</summary>
public sealed class CommittedLoad
{
    public required string StoreId { get; init; }
    public required DateOnly ShipDate { get; init; }
    public int Orders { get; private set; }
    public int Items { get; private set; }

    /// <summary>Optimistic concurrency token. SQLite also serializes writers, but on a server database
    /// (Azure SQL / Cosmos) this is what stops two writers from both taking the last slot.</summary>
    public int RowVersion { get; private set; }

    public void Reserve(int orders, int items)
    {
        Orders += orders;
        Items += items;
        RowVersion++;
    }

    public void Release(int orders, int items)
    {
        if (orders > Orders || items > Items)
            throw new InvalidOperationException($"Committed load for {StoreId}/{ShipDate} would go negative.");
        Orders -= orders;
        Items -= items;
        RowVersion++;
    }
}

/// <summary>Inbox / idempotency record: one row per message id that changed (or deliberately did not change) state.</summary>
public sealed class ProcessedMessage
{
    public required string MessageId { get; init; }
    public required string OrderId { get; init; }
    public required string Outcome { get; init; }
    public DateTimeOffset ProcessedAtUtc { get; init; }
}

/// <summary>Audit trail of every delivery, duplicates and dead letters included. It produces the README outcome table.</summary>
public sealed class IntakeLogEntry
{
    public long Id { get; init; }
    public string? MessageId { get; init; }
    public string? OrderId { get; init; }
    public int? Version { get; init; }
    public required string Outcome { get; init; }
    public string ReasonCodes { get; init; } = "";
    public string? Note { get; init; }
    public DateTimeOffset ProcessedAtUtc { get; init; }
}

/// <summary>Transactional outbox: a decision event is written in the same transaction as the decision itself.</summary>
public sealed class OutboxMessage
{
    public long Id { get; init; }
    public required string EventType { get; init; }
    public required string OrderId { get; init; }
    public required string Payload { get; init; }
    public DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset? DispatchedAtUtc { get; set; }
}
