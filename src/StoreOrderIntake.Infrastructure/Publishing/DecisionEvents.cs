using System.Collections.Concurrent;
using System.Text.Json;
using StoreOrderIntake.Infrastructure.Messaging;

namespace StoreOrderIntake.Infrastructure.Publishing;

/// <summary>
/// Published to OMS for every accept/reject decision. Consumers should dedupe on
/// (<see cref="OrderId"/>, <see cref="Version"/>), because delivery from the outbox is at-least-once.
/// </summary>
public sealed record DecisionEvent(
    string EventType,
    string OrderId,
    int Version,
    string MessageId,
    string? StoreId,
    string? Carrier,
    DateOnly? ShipDate,
    int ItemCount,
    IReadOnlyList<string> ReasonCodes,
    DateTimeOffset DecidedAt)
{
    public const string OrderAccepted = nameof(OrderAccepted);
    public const string OrderRejected = nameof(OrderRejected);

    public string Serialize() => JsonSerializer.Serialize(this, OmsMessageParser.JsonOptions);
    public static DecisionEvent Deserialize(string json) => JsonSerializer.Deserialize<DecisionEvent>(json, OmsMessageParser.JsonOptions)!;
}

/// <summary>An output channel for decisions. Swap in a Service Bus topic sender in Azure.</summary>
public interface IDecisionPublisher
{
    Task PublishAsync(DecisionEvent decision, CancellationToken ct);
}

/// <summary>In-memory bus. The API exposes it at <c>GET /decisions</c>, and tests read it.</summary>
public sealed class InMemoryDecisionBus : IDecisionPublisher
{
    private const int Capacity = 10_000;
    private readonly ConcurrentQueue<DecisionEvent> _events = new();

    public Task PublishAsync(DecisionEvent decision, CancellationToken ct)
    {
        _events.Enqueue(decision);
        while (_events.Count > Capacity) _events.TryDequeue(out _);
        return Task.CompletedTask;
    }

    public IReadOnlyList<DecisionEvent> Snapshot() => _events.ToArray();
}

/// <summary>Appends one JSON line per decision, so the published stream can be inspected or replayed.</summary>
public sealed class JsonLinesFileDecisionPublisher(string path) : IDecisionPublisher
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string Path { get; } = path;

    public async Task PublishAsync(DecisionEvent decision, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            await File.AppendAllTextAsync(Path, decision.Serialize() + Environment.NewLine, ct);
        }
        finally
        {
            _gate.Release();
        }
    }
}
