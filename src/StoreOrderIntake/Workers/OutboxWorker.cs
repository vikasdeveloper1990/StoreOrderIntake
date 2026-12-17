using Microsoft.EntityFrameworkCore;
using StoreOrderIntake.Data;
using StoreOrderIntake.Services;

namespace StoreOrderIntake.Workers;

/// <summary>
/// Publishes saved decision events (the outbox) through <see cref="IDecisionPublisher"/>. An event is only
/// published after its decision is committed, and it is retried until it is published, so OMS receives
/// every decision at least once.
/// </summary>
public class OutboxWorker(IDbContextFactory<IntakeDbContext> dbFactory, IDecisionPublisher publisher, ILogger<OutboxWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(500));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await PublishPendingAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Publishing decisions failed, will retry");
            }
        }
    }

    private async Task PublishPendingAsync(CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pending = await db.DecisionEvents.Where(e => e.PublishedAt == null).OrderBy(e => e.Id).ToListAsync(ct);

        foreach (var decision in pending)
        {
            await publisher.PublishAsync(decision.Payload, ct);
            decision.PublishedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(ct);
    }
}
