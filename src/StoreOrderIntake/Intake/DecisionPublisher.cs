using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StoreOrderIntake.Data;

namespace StoreOrderIntake.Intake;

/// <summary>
/// Publishes saved decision events (the outbox) to the output channel, here a JSON-lines file. An event
/// is only published after its decision is committed, and it is retried until it is published, so OMS
/// receives every decision at least once.
/// </summary>
public class DecisionPublisher(IDbContextFactory<IntakeDbContext> dbFactory, IOptions<IntakeOptions> options, ILogger<DecisionPublisher> logger)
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

    public async Task<int> PublishPendingAsync(CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var pending = await db.DecisionEvents.Where(e => e.PublishedAt == null).OrderBy(e => e.Id).ToListAsync(ct);
        if (pending.Count == 0)
            return 0;

        var path = Path.GetFullPath(options.Value.DecisionsFile);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        foreach (var decision in pending)
        {
            await File.AppendAllTextAsync(path, decision.Payload + Environment.NewLine, ct);
            decision.PublishedAt = DateTimeOffset.UtcNow;
        }

        await db.SaveChangesAsync(ct);
        return pending.Count;
    }
}
