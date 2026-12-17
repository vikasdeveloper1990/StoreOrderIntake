using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StoreOrderIntake.Data;
using StoreOrderIntake.Rules;

namespace StoreOrderIntake.Intake;

public enum IntakeOutcome
{
    Accepted,
    Rejected,
    Duplicate, // messageId already processed
    Stale,     // an equal or newer version of the order is already stored
    Invalid,   // envelope unusable (no id, version, sentAt or known type)
}

public record IntakeResult(string? MessageId, string? OrderId, IntakeOutcome Outcome, List<string> ReasonCodes);

/// <summary>
/// Processes one OMS message inside a single transaction, so it is safe with redeliveries and parallel
/// consumers. It checks the messageId, checks the version, decides, and saves the order, the committed
/// load and the decision event together.
/// </summary>
public class IntakeProcessor(IDbContextFactory<IntakeDbContext> dbFactory, OrderEvaluator evaluator, ILogger<IntakeProcessor> logger)
{
    public async Task<IntakeResult> ProcessAsync(OmsMessage message, CancellationToken ct = default)
    {
        var envelopeError = message.GetEnvelopeError();
        if (envelopeError != null)
        {
            logger.LogWarning("Dropping message {MessageId}: {Error}", message.MessageId, envelopeError);
            return new IntakeResult(message.MessageId, message.OrderId, IntakeOutcome.Invalid, []);
        }

        await using var db = await dbFactory.CreateDbContextAsync(ct);

        // On SQLite this starts with BEGIN IMMEDIATE and takes the write lock, so concurrent messages are
        // applied one at a time. Two orders can't both take the last slot.
        await using var transaction = await db.Database.BeginTransactionAsync(ct);

        if (await db.ProcessedMessages.AnyAsync(m => m.MessageId == message.MessageId, ct))
        {
            logger.LogInformation("{MessageId} already processed, ignoring", message.MessageId);
            return new IntakeResult(message.MessageId, message.OrderId, IntakeOutcome.Duplicate, []);
        }

        var existing = await db.Orders.FindAsync([message.OrderId], ct);

        var result = existing != null && message.Version <= existing.Version
            ? new IntakeResult(message.MessageId, message.OrderId, IntakeOutcome.Stale, [])
            : await DecideAsync(db, message, existing, ct);

        db.ProcessedMessages.Add(new ProcessedMessage
        {
            MessageId = message.MessageId!,
            OrderId = message.OrderId!,
            Outcome = result.Outcome.ToString(),
            ProcessedAt = DateTimeOffset.UtcNow,
        });

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        logger.LogInformation("{MessageId} {OrderId} v{Version}: {Outcome} {Reasons}",
            message.MessageId, message.OrderId, message.Version, result.Outcome, string.Join(",", result.ReasonCodes));
        return result;
    }

    private async Task<IntakeResult> DecideAsync(IntakeDbContext db, OmsMessage message, OrderRecord? existing, CancellationToken ct)
    {
        var order = message.ToOrder();

        // The new version replaces the old one, so give back the capacity the old version was holding.
        if (existing?.Status == OrderStatus.Accepted)
        {
            var previousLoad = await db.CommittedLoads.FindAsync([existing.StoreId, existing.ShipDate!.Value], ct);
            previousLoad!.Orders -= 1;
            previousLoad.Items -= existing.ItemCount;
        }

        CommittedLoad? load = null;
        if (order.StoreId != null && order.ShipDate != null)
            load = await db.CommittedLoads.FindAsync([order.StoreId, order.ShipDate.Value], ct);

        var decision = evaluator.Evaluate(order, message.SentAt!.Value, load?.Orders ?? 0, load?.Items ?? 0);

        if (decision.Accepted)
        {
            if (load == null)
            {
                load = new CommittedLoad { StoreId = order.StoreId!, ShipDate = order.ShipDate!.Value };
                db.CommittedLoads.Add(load);
            }
            load.Orders += 1;
            load.Items += order.ItemCount;
        }

        if (existing == null)
        {
            existing = new OrderRecord { OrderId = message.OrderId! };
            db.Orders.Add(existing);
        }

        existing.Version = message.Version!.Value;
        existing.StoreId = order.StoreId;
        existing.Carrier = order.Carrier;
        existing.ShipDate = order.ShipDate;
        existing.ItemCount = order.ItemCount;
        existing.Status = decision.Accepted ? OrderStatus.Accepted : OrderStatus.Rejected;
        existing.ReasonCodes = string.Join(",", decision.ReasonCodes);
        existing.DecidedAt = message.SentAt.Value;

        var eventType = decision.Accepted ? "OrderAccepted" : "OrderRejected";
        db.DecisionEvents.Add(new DecisionEvent
        {
            OrderId = existing.OrderId,
            EventType = eventType,
            Payload = JsonSerializer.Serialize(new
            {
                eventType,
                existing.OrderId,
                existing.Version,
                existing.StoreId,
                existing.Carrier,
                existing.ShipDate,
                decision.ReasonCodes,
                existing.DecidedAt,
            }, JsonSerializerOptions.Web),
        });

        var outcome = decision.Accepted ? IntakeOutcome.Accepted : IntakeOutcome.Rejected;
        return new IntakeResult(message.MessageId, message.OrderId, outcome, decision.ReasonCodes);
    }
}
