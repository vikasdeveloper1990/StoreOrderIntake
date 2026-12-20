using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StoreOrderIntake.Data;
using StoreOrderIntake.Models.Domain;
using StoreOrderIntake.Models.Entities;
using StoreOrderIntake.Models.Messages;
using StoreOrderIntake.Rules;

namespace StoreOrderIntake.Services;

/// <summary>
/// Processes one OMS message inside a single transaction, so it is safe with redeliveries and parallel
/// consumers. It checks the messageId, checks the version, decides, and saves the order, the committed
/// load and the decision event together.
/// </summary>
public class OrderIntakeService(IDbContextFactory<IntakeDbContext> dbFactory, OrderEvaluator evaluator, ILogger<OrderIntakeService> logger)
    : IOrderIntakeService
{
    public async Task<IntakeResult> ProcessAsync(OmsMessage message, CancellationToken ct = default)
    {
        var envelopeError = GetEnvelopeError(message);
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
        var order = ToOrder(message);

        // The new version replaces the old one, so give back the capacity the old version was holding.
        if (existing?.Status == OrderStatus.Accepted)
        {
            var previousLoad = await db.CommittedLoads.FindAsync([existing.StoreId, existing.ShipDate!.Value], ct);
            previousLoad!.Orders -= 1;
            previousLoad.Items -= existing.ItemCount;
        }

        CommittedLoad? storeCommitedLoad = null;
        if (order.StoreId != null && order.ShipDate != null)
            storeCommitedLoad = await db.CommittedLoads.FindAsync([order.StoreId, order.ShipDate.Value], ct);

        var decision = evaluator.Evaluate(order, message.SentAt!.Value, storeCommitedLoad?.Orders ?? 0, storeCommitedLoad?.Items ?? 0);

        if (decision.Accepted)
        {
            if (storeCommitedLoad == null)
            {
                storeCommitedLoad = new CommittedLoad { StoreId = order.StoreId!, ShipDate = order.ShipDate!.Value };
                db.CommittedLoads.Add(storeCommitedLoad);
            }
            storeCommitedLoad.Orders += 1;
            storeCommitedLoad.Items += order.ItemCount;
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

    /// <summary>
    /// Returns why the message can't be processed at all, or null if it can. A message that fails here has
    /// no usable id, version or time, so it can't be tied to an order version and is dropped and logged.
    /// </summary>
    private static string? GetEnvelopeError(OmsMessage message)
    {
        if (string.IsNullOrWhiteSpace(message.MessageId)) return "Missing messageId";
        if (string.IsNullOrWhiteSpace(message.OrderId)) return "Missing orderId";
        if (message.Version is null or < 1) return "Missing or invalid version";
        if (message.SentAt == null) return "Missing sentAt";
        if (message.Type is not ("OrderCreated" or "OrderUpdated")) return $"Unsupported type '{message.Type}'";
        return null;
    }

    /// <summary>OrderCreated and OrderUpdated both carry the full order, so both map the same way.</summary>
    private static Order ToOrder(OmsMessage message)
    {
        var payload = message.Payload;
        DateOnly? shipDate = DateOnly.TryParseExact(payload?.ShipDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? date
            : null;

        var items = payload?.Items?.Select(i => new OrderLine(i.Sku, i.Qty)).ToList() ?? [];

        return new Order(payload?.StoreId, payload?.Carrier, shipDate, items);
    }
}
