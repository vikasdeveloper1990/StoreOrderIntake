using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using StoreOrderIntake.Domain.Decisions;
using StoreOrderIntake.Infrastructure.Intake;
using StoreOrderIntake.Infrastructure.Messaging;
using StoreOrderIntake.Infrastructure.Persistence;
using StoreOrderIntake.Infrastructure.Publishing;

namespace StoreOrderIntake.Tests.Intake;

/// <summary>
/// A real IntakeProcessor over a real SQLite file. It is a file, not :memory:, so concurrent tests use
/// separate connections, just like production.
/// </summary>
internal sealed class IntakeHarness : IAsyncDisposable
{
    private readonly string _dbPath;

    private IntakeHarness(string dbPath, IDbContextFactory<IntakeDbContext> factory)
    {
        _dbPath = dbPath;
        Factory = factory;
        Processor = new IntakeProcessor(factory, new OrderDecisionEngine(TestData.Config), new OutboxSignal(), TimeProvider.System, NullLogger<IntakeProcessor>.Instance);
        Dispatcher = new OutboxDispatcher(factory, [Bus], new OutboxSignal(), TimeProvider.System, NullLogger<OutboxDispatcher>.Instance);
    }

    public IDbContextFactory<IntakeDbContext> Factory { get; }
    public IntakeProcessor Processor { get; }
    public OutboxDispatcher Dispatcher { get; }
    public InMemoryDecisionBus Bus { get; } = new();

    public static async Task<IntakeHarness> CreateAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"intake-test-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<IntakeDbContext>().UseSqlite($"Data Source={path}").Options;
        var factory = new PooledDbContextFactory<IntakeDbContext>(options);

        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.Database.EnsureCreatedAsync();
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
        }

        return new IntakeHarness(path, factory);
    }

    public Task<IntakeResult> SendAsync(OmsMessage message) => Processor.ProcessAsync(message);

    public async Task<(int Orders, int Items)> LoadAsync(string storeId, string shipDate)
    {
        await using var db = await Factory.CreateDbContextAsync();
        var load = await db.CommittedLoads.FindAsync(storeId, TestData.D(shipDate));
        return (load?.Orders ?? 0, load?.Items ?? 0);
    }

    public async Task<OrderRecord?> OrderAsync(string orderId)
    {
        await using var db = await Factory.CreateDbContextAsync();
        return await db.Orders.FindAsync(orderId);
    }

    public async ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            try { File.Delete(_dbPath + suffix); } catch (IOException) { /* best effort */ }
        }
    }

    public static OmsMessage Msg(
        string messageId, string orderId, int version = 1, int qty = 1,
        string sentAt = "2026-11-22T14:00:00Z", string store = "101", string carrier = "PARCEL",
        string shipDate = "2026-11-23", string? type = null) => new()
    {
        MessageId = messageId,
        OrderId = orderId,
        Version = version,
        Type = type ?? (version == 1 ? OmsMessage.Types.OrderCreated : OmsMessage.Types.OrderUpdated),
        SentAt = TestData.Utc(sentAt),
        Payload = new OmsOrderPayload
        {
            StoreId = store,
            Carrier = carrier,
            ShipDate = shipDate,
            Items = [new OmsOrderItem { Sku = "SKU", Qty = qty }],
        },
    };
}
