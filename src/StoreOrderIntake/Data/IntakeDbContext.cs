using Microsoft.EntityFrameworkCore;
using StoreOrderIntake.Models.Entities;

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
