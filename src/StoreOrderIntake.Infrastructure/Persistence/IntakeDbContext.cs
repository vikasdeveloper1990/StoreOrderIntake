using Microsoft.EntityFrameworkCore;

namespace StoreOrderIntake.Infrastructure.Persistence;

public sealed class IntakeDbContext(DbContextOptions<IntakeDbContext> options) : DbContext(options)
{
    public DbSet<OrderRecord> Orders => Set<OrderRecord>();
    public DbSet<CommittedLoad> CommittedLoads => Set<CommittedLoad>();
    public DbSet<ProcessedMessage> ProcessedMessages => Set<ProcessedMessage>();
    public DbSet<IntakeLogEntry> IntakeLog => Set<IntakeLogEntry>();
    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<OrderRecord>(e =>
        {
            e.HasKey(x => x.OrderId);
            e.Property(x => x.Status).HasConversion<string>();
            e.HasIndex(x => new { x.StoreId, x.ShipDate });
        });

        model.Entity<CommittedLoad>(e =>
        {
            e.HasKey(x => new { x.StoreId, x.ShipDate });
            e.Property(x => x.RowVersion).IsConcurrencyToken();
        });

        model.Entity<ProcessedMessage>(e => e.HasKey(x => x.MessageId));

        model.Entity<IntakeLogEntry>(e => e.HasKey(x => x.Id));

        model.Entity<OutboxMessage>(e =>
        {
            e.HasKey(x => x.Id);
            e.HasIndex(x => x.DispatchedAtUtc);
        });
    }
}
