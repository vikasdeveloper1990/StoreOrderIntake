using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using StoreOrderIntake.Infrastructure.Persistence;

namespace StoreOrderIntake.Infrastructure.Publishing;

/// <summary>Wakes the dispatcher as soon as a decision is committed, so it doesn't have to poll on a timer.</summary>
public sealed class OutboxSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Notify()
    {
        if (_signal.CurrentCount == 0)
        {
            try { _signal.Release(); } catch (SemaphoreFullException) { /* already signalled */ }
        }
    }

    public Task WaitAsync(TimeSpan timeout, CancellationToken ct) => _signal.WaitAsync(timeout, ct);
}

/// <summary>
/// Moves committed decision events from the outbox to every <see cref="IDecisionPublisher"/>. A decision
/// can't be published without being committed, and a committed one can't be lost. If publishing fails,
/// the row stays pending and is retried, so delivery is at-least-once.
/// </summary>
public sealed class OutboxDispatcher(
    IDbContextFactory<IntakeDbContext> dbFactory,
    IEnumerable<IDecisionPublisher> publishers,
    OutboxSignal signal,
    TimeProvider clock,
    ILogger<OutboxDispatcher> logger) : BackgroundService
{
    private readonly SemaphoreSlim _single = new(1, 1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DispatchPendingAsync(stoppingToken);
                await signal.WaitAsync(TimeSpan.FromSeconds(1), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Outbox dispatch failed; will retry.");
                await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
            }
        }
    }

    /// <summary>Publishes all pending events in commit order. Returns how many were dispatched.</summary>
    public async Task<int> DispatchPendingAsync(CancellationToken ct)
    {
        await _single.WaitAsync(ct);
        try
        {
            var total = 0;
            while (true)
            {
                await using var db = await dbFactory.CreateDbContextAsync(ct);
                var batch = await db.Outbox.Where(o => o.DispatchedAtUtc == null).OrderBy(o => o.Id).Take(100).ToListAsync(ct);
                if (batch.Count == 0) return total;

                foreach (var row in batch)
                {
                    var evt = DecisionEvent.Deserialize(row.Payload);
                    foreach (var publisher in publishers)
                        await publisher.PublishAsync(evt, ct);
                    row.DispatchedAtUtc = clock.GetUtcNow();
                    await db.SaveChangesAsync(ct); // mark each row as it goes, so a crash re-sends at most one event
                    total++;
                }
            }
        }
        finally
        {
            _single.Release();
        }
    }
}
