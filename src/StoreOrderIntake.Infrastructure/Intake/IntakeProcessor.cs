using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using StoreOrderIntake.Domain.Decisions;
using StoreOrderIntake.Infrastructure.Messaging;
using StoreOrderIntake.Infrastructure.Persistence;
using StoreOrderIntake.Infrastructure.Publishing;

namespace StoreOrderIntake.Infrastructure.Intake;

public enum IntakeOutcome
{
    Accepted,
    Rejected,
    /// <summary>Same messageId already processed (at-least-once redelivery). No state change.</summary>
    Duplicate,
    /// <summary>Order version not newer than what is stored (out-of-order delivery). No state change.</summary>
    Stale,
    /// <summary>Envelope unreadable (no id, version or type), so it can't be applied. Parked for a human.</summary>
    DeadLettered,
}

public sealed record IntakeResult(
    string? MessageId,
    string? OrderId,
    int? Version,
    IntakeOutcome Outcome,
    IReadOnlyList<string> ReasonCodes,
    string? Note);

/// <summary>
/// Applies one OMS message. Everything happens in a single database transaction, so it is safe to call
/// concurrently and to redeliver:
/// 1. idempotency check on messageId (inbox),
/// 2. version check (newer versions win, older ones are stale),
/// 3. release the previous version's load, then decide the new version against current committed load,
/// 4. persist order + load + inbox + audit + outbox event, then commit.
/// </summary>
public sealed class IntakeProcessor(
    IDbContextFactory<IntakeDbContext> dbFactory,
    OrderDecisionEngine engine,
    OutboxSignal outboxSignal,
    TimeProvider clock,
    ILogger<IntakeProcessor> logger)
{
    private const int MaxAttempts = 8;

    public async Task<IntakeResult> ProcessAsync(OmsMessage message, CancellationToken ct = default)
    {
        if (message.ValidateEnvelope() is { } envelopeError)
            return await DeadLetterAsync(message, envelopeError, ct);

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var result = await ProcessOnceAsync(message, ct);
                if (result.Outcome is IntakeOutcome.Accepted or IntakeOutcome.Rejected)
                    outboxSignal.Notify();

                logger.LogInformation("{MessageId} {OrderId} v{Version}: {Outcome} {Reasons}",
                    result.MessageId, result.OrderId, result.Version, result.Outcome, string.Join(",", result.ReasonCodes));
                return result;
            }
            catch (Exception ex) when (attempt < MaxAttempts && IsTransient(ex))
            {
                // Lost an optimistic-concurrency race or hit a busy database. Re-read and decide again.
                logger.LogDebug(ex, "Transient conflict on {MessageId}, attempt {Attempt}", message.MessageId, attempt);
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 25) * attempt), ct);
            }
        }
    }

    private async Task<IntakeResult> ProcessOnceAsync(OmsMessage message, CancellationToken ct)
    {
        var messageId = message.MessageId!;
        var orderId = message.OrderId!;
        var version = message.Version!.Value;
        var sentAt = message.SentAt!.Value;

        await using var db = await dbFactory.CreateDbContextAsync(ct);
        // On SQLite this is BEGIN IMMEDIATE: it takes the write lock up front, so the read-decide-write
        // below can't interleave with another writer.
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // 1. Idempotency
        if (await db.ProcessedMessages.AnyAsync(p => p.MessageId == messageId, ct))
        {
            return await CompleteAsync(db, tx, new IntakeResult(messageId, orderId, version, IntakeOutcome.Duplicate, [],
                "Duplicate delivery of an already-processed messageId; ignored."), recordInbox: false, ct);
        }

        // 2. Versioning. Each message is a full snapshot, so the highest version is the truth.
        var existing = await db.Orders.FindAsync([orderId], ct);
        if (existing is not null && existing.Version >= version)
        {
            return await CompleteAsync(db, tx, new IntakeResult(messageId, orderId, version, IntakeOutcome.Stale, [],
                $"Version {version} is not newer than stored version {existing.Version}; ignored."), recordInbox: true, ct);
        }

        var request = message.ToOrderRequest();
        var firstSeen = existing is null;

        // 3a. A new version replaces the old one, so give back the capacity the old version held.
        if (existing is { Status: OrderStatus.Accepted, StoreId: not null, ShipDate: not null })
        {
            var previous = await db.CommittedLoads.FindAsync([existing.StoreId, existing.ShipDate.Value], ct)
                           ?? throw new InvalidOperationException($"Missing committed load for accepted order {orderId}.");
            previous.Release(1, existing.ItemCount);
        }

        // 3b. Decide against committed load, which now excludes this order's previous version.
        CommittedLoad? bucket = null;
        if (request.StoreId is not null && request.ShipDate is not null)
            bucket = await db.CommittedLoads.FindAsync([request.StoreId, request.ShipDate.Value], ct);

        var decision = engine.Decide(request, sentAt, bucket is null ? Load.Empty : new Load(bucket.Orders, bucket.Items));

        if (decision.Accepted)
        {
            if (bucket is null)
            {
                bucket = new CommittedLoad { StoreId = request.StoreId!, ShipDate = request.ShipDate!.Value };
                db.CommittedLoads.Add(bucket);
            }
            bucket.Reserve(1, request.ItemCount);
        }

        // 4. Persist the order snapshot and its decision.
        if (existing is null)
        {
            existing = new OrderRecord { OrderId = orderId, LastMessageId = messageId };
            db.Orders.Add(existing);
        }

        existing.Version = version;
        existing.StoreId = request.StoreId;
        existing.Carrier = request.Carrier;
        existing.ShipDate = request.ShipDate;
        existing.ItemCount = request.ItemCount;
        existing.ItemsJson = JsonSerializer.Serialize(request.Items, OmsMessageParser.JsonOptions);
        existing.Status = decision.Accepted ? OrderStatus.Accepted : OrderStatus.Rejected;
        existing.ReasonCodes = string.Join(",", decision.ReasonCodes);
        existing.LastMessageId = messageId;
        existing.DecidedAt = sentAt;

        var evt = new DecisionEvent(
            decision.Accepted ? DecisionEvent.OrderAccepted : DecisionEvent.OrderRejected,
            orderId, version, messageId, request.StoreId, request.Carrier, request.ShipDate, request.ItemCount,
            decision.ReasonCodes, sentAt);

        db.Outbox.Add(new OutboxMessage
        {
            EventType = evt.EventType,
            OrderId = orderId,
            Payload = evt.Serialize(),
            CreatedAtUtc = clock.GetUtcNow(),
        });

        var note = firstSeen && message.Type == OmsMessage.Types.OrderUpdated
            ? "Update arrived before the order was created; applied as the current snapshot."
            : null;

        return await CompleteAsync(db, tx, new IntakeResult(messageId, orderId, version,
            decision.Accepted ? IntakeOutcome.Accepted : IntakeOutcome.Rejected, decision.ReasonCodes, note), recordInbox: true, ct);
    }

    private async Task<IntakeResult> CompleteAsync(
        IntakeDbContext db, Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction tx, IntakeResult result, bool recordInbox, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        if (recordInbox)
        {
            db.ProcessedMessages.Add(new ProcessedMessage
            {
                MessageId = result.MessageId!, OrderId = result.OrderId!, Outcome = result.Outcome.ToString(), ProcessedAtUtc = now,
            });
        }

        db.IntakeLog.Add(ToLog(result, now));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    private async Task<IntakeResult> DeadLetterAsync(OmsMessage message, string error, CancellationToken ct)
    {
        var result = new IntakeResult(message.MessageId, message.OrderId, message.Version, IntakeOutcome.DeadLettered, [], error);
        logger.LogWarning("Dead-lettered message {MessageId}: {Error}", message.MessageId, error);
        await RecordUnparseableAsync(result, ct);
        return result;
    }

    /// <summary>Writes an audit row for a message that never reached the decision logic.</summary>
    public async Task RecordUnparseableAsync(IntakeResult result, CancellationToken ct)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        db.IntakeLog.Add(ToLog(result, clock.GetUtcNow()));
        await db.SaveChangesAsync(ct);
    }

    private static IntakeLogEntry ToLog(IntakeResult r, DateTimeOffset now) => new()
    {
        MessageId = r.MessageId,
        OrderId = r.OrderId,
        Version = r.Version,
        Outcome = r.Outcome.ToString(),
        ReasonCodes = string.Join(",", r.ReasonCodes),
        Note = r.Note,
        ProcessedAtUtc = now,
    };

    private static bool IsTransient(Exception ex) => ex switch
    {
        DbUpdateException => true, // concurrency token mismatch or unique-key race (e.g. two first deliveries)
        SqliteException { SqliteErrorCode: 5 or 6 } => true, // SQLITE_BUSY / SQLITE_LOCKED
        _ when ex.InnerException is not null => IsTransient(ex.InnerException),
        _ => false,
    };
}
