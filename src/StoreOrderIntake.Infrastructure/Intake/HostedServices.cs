using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StoreOrderIntake.Infrastructure.Messaging;
using StoreOrderIntake.Infrastructure.Persistence;

namespace StoreOrderIntake.Infrastructure.Intake;

/// <summary>Creates the schema before any consumer starts. EnsureCreated is used instead of migrations (see README).</summary>
public sealed class DatabaseInitializer(
    IDbContextFactory<IntakeDbContext> dbFactory,
    IOptions<IntakeOptions> options,
    ILogger<DatabaseInitializer> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (options.Value.ResetDatabaseOnStartup)
            await db.Database.EnsureDeletedAsync(ct);

        await db.Database.EnsureCreatedAsync(ct);

        // WAL lets the read API query while the consumer writes.
        if (db.Database.IsSqlite())
            await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", ct);

        logger.LogInformation("Database ready ({DataSource}).", new SqliteConnectionStringBuilder(db.Database.GetConnectionString()).DataSource);
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}

/// <summary>Runs one consumer per lane. Lanes run in parallel, and each lane is processed sequentially.</summary>
public sealed class IntakeWorker(IntakeQueue queue, IntakeProcessor processor, ILogger<IntakeWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, queue.LaneCount).Select(lane => ConsumeLaneAsync(lane, stoppingToken)));

    private async Task ConsumeLaneAsync(int lane, CancellationToken ct)
    {
        try
        {
            await foreach (var message in queue.Lane(lane).ReadAllAsync(ct))
            {
                try
                {
                    await processor.ProcessAsync(message, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // With a real broker this would abandon the message for redelivery, and after N attempts
                    // it would go to the DLQ. Here we log it and keep the lane moving.
                    logger.LogError(ex, "Failed to process {MessageId} on lane {Lane}", message.MessageId, lane);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }
}

/// <summary>Replays the provided OMS message file into the queue in arrival order, to simulate the upstream feed.</summary>
public sealed class SeedMessageLoader(
    IntakeQueue queue,
    IntakeProcessor processor,
    IOptions<IntakeOptions> options,
    ILogger<SeedMessageLoader> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var path = options.Value.SeedMessagesPath;
        if (string.IsNullOrWhiteSpace(path)) return;

        path = PathResolver.FromBaseDirectory(path);
        var entries = OmsMessageParser.ParseArray(await File.ReadAllTextAsync(path, stoppingToken));
        foreach (var (index, message, error) in entries)
        {
            if (message is null)
            {
                await processor.RecordUnparseableAsync(new IntakeResult(null, null, null, IntakeOutcome.DeadLettered, [],
                    $"Entry #{index} unreadable: {error}"), stoppingToken);
                continue;
            }
            await queue.EnqueueAsync(message, stoppingToken);
        }

        logger.LogInformation("Seeded {Count} messages from {Path}.", entries.Count, path);
    }
}
