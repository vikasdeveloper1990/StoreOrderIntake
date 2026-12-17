using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging.Abstractions;
using StoreOrderIntake.Data;
using StoreOrderIntake.Models.Domain;
using StoreOrderIntake.Models.Entities;
using StoreOrderIntake.Models.Messages;
using StoreOrderIntake.Services;
using StoreOrderIntake.Rules;

namespace StoreOrderIntake.Tests.Services;

/// <summary>
/// A real SQLite database file for one test. It is a file rather than in-memory so that parallel calls
/// use separate connections, as they do in the app.
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"intake-{Guid.NewGuid():N}.db");

    public TestDatabase()
    {
        var options = new DbContextOptionsBuilder<IntakeDbContext>().UseSqlite($"Data Source={_path}").Options;
        Factory = new PooledDbContextFactory<IntakeDbContext>(options);
        using var db = Factory.CreateDbContext();
        db.Database.EnsureCreated();

        Processor = new OrderIntakeService(Factory, new OrderEvaluator(TestData.Config), NullLogger<OrderIntakeService>.Instance);
    }

    public IDbContextFactory<IntakeDbContext> Factory { get; }
    public OrderIntakeService Processor { get; }

    public Task<IntakeResult> SendAsync(OmsMessage message) => Processor.ProcessAsync(message);

    public async Task<(int Orders, int Items)> LoadAsync(string storeId, string shipDate)
    {
        await using var db = await Factory.CreateDbContextAsync();
        var load = await db.CommittedLoads.FindAsync(storeId, TestData.Date(shipDate));
        return (load?.Orders ?? 0, load?.Items ?? 0);
    }

    public async Task<OrderRecord?> OrderAsync(string orderId)
    {
        await using var db = await Factory.CreateDbContextAsync();
        return await db.Orders.FindAsync(orderId);
    }

    public async Task<List<DecisionEvent>> DecisionEventsAsync()
    {
        await using var db = await Factory.CreateDbContextAsync();
        return await db.DecisionEvents.OrderBy(e => e.Id).ToListAsync();
    }

    public ValueTask DisposeAsync()
    {
        SqliteConnection.ClearAllPools();
        File.Delete(_path);
        return ValueTask.CompletedTask;
    }
}
