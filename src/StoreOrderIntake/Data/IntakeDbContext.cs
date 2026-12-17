using Microsoft.EntityFrameworkCore;

namespace StoreOrderIntake.Data;

public class IntakeDbContext(DbContextOptions<IntakeDbContext> options) : DbContext(options)
{
    public DbSet<OrderRecord> Orders => Set<OrderRecord>();
    public DbSet<CommittedLoad> CommittedLoads => Set<CommittedLoad>();
    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();
    public DbSet<DecisionEvent> DecisionEvents => Set<DecisionEvent>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<OrderRecord>().HasKey(o => o.OrderId);
        modelBuilder.Entity<OrderRecord>().Property(o => o.Status).HasConversion<string>();
        modelBuilder.Entity<CommittedLoad>().HasKey(l => new { l.StoreId, l.ShipDate });
        modelBuilder.Entity<ProcessedMessage>().HasKey(m => m.MessageId);
    }
}

public enum OrderStatus
{
    Accepted,
    Rejected,
}

/// <summary>The latest version of an order and the decision made for it.</summary>
public class OrderRecord
{
    public string OrderId { get; set; } = "";
    public int Version { get; set; }
    public string? StoreId { get; set; }
    public string? Carrier { get; set; }
    public DateOnly? ShipDate { get; set; }
    public int ItemCount { get; set; }
    public OrderStatus Status { get; set; }
    public string ReasonCodes { get; set; } = ""; // comma-separated
    public DateTimeOffset DecidedAt { get; set; } // sentAt of the deciding message
}

/// <summary>Accepted orders and items for one store and ship date.</summary>
public class CommittedLoad
{
    public string StoreId { get; set; } = "";
    public DateOnly ShipDate { get; set; }
    public int Orders { get; set; }
    public int Items { get; set; }
}

/// <summary>Every messageId we have handled. Lets us ignore redeliveries.</summary>
public class ProcessedMessage
{
    public string MessageId { get; set; } = "";
    public string OrderId { get; set; } = "";
    public string Outcome { get; set; } = "";
    public DateTimeOffset ProcessedAt { get; set; }
}

/// <summary>Outbox: decision events saved with the decision, then published by <c>DecisionPublisher</c>.</summary>
public class DecisionEvent
{
    public long Id { get; set; }
    public string OrderId { get; set; } = "";
    public string EventType { get; set; } = ""; // OrderAccepted / OrderRejected
    public string Payload { get; set; } = "";   // JSON sent to OMS
    public DateTimeOffset? PublishedAt { get; set; }
}
