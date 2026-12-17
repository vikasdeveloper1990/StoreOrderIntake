using System.Threading.Channels;
using StoreOrderIntake.Infrastructure.Messaging;

namespace StoreOrderIntake.Infrastructure.Intake;

/// <summary>
/// An in-process stand-in for a partitioned broker (Service Bus sessions). Each message goes to a lane
/// chosen by its partition key (store + ship date). Lanes are processed in parallel, and messages within a
/// lane are processed in arrival order. Contention for the same capacity bucket is therefore decided in
/// arrival order, while different buckets scale out. Correctness doesn't depend on this: the processor's
/// transaction enforces it anyway. Lanes make results predictable and avoid retry storms on hot buckets.
/// </summary>
public sealed class IntakeQueue
{
    private readonly Channel<OmsMessage>[] _lanes;
    private long _enqueued;

    public IntakeQueue(int partitions)
    {
        _lanes = Enumerable.Range(0, Math.Max(1, partitions))
            .Select(_ => Channel.CreateUnbounded<OmsMessage>(new UnboundedChannelOptions { SingleReader = true }))
            .ToArray();
    }

    public int LaneCount => _lanes.Length;
    public long Enqueued => Interlocked.Read(ref _enqueued);

    public ChannelReader<OmsMessage> Lane(int index) => _lanes[index].Reader;

    public ValueTask EnqueueAsync(OmsMessage message, CancellationToken ct = default)
    {
        Interlocked.Increment(ref _enqueued);
        return _lanes[LaneFor(message)].Writer.WriteAsync(message, ct);
    }

    public void Complete()
    {
        foreach (var lane in _lanes) lane.Writer.TryComplete();
    }

    public int LaneFor(OmsMessage message) => (int)(Fnv1a(PartitionKey(message)) % (uint)_lanes.Length);

    /// <summary>Store and ship date when known. Otherwise the order id, so every version of an order stays together.</summary>
    public static string PartitionKey(OmsMessage m) =>
        m.Payload is { StoreId: { } store, ShipDate: { } date } ? $"{store}|{date}" : m.OrderId ?? m.MessageId ?? "";

    /// <summary>A stable hash. <c>string.GetHashCode</c> is randomized per process.</summary>
    private static uint Fnv1a(string value)
    {
        var hash = 2166136261u;
        foreach (var c in value)
        {
            hash ^= c;
            hash *= 16777619u;
        }
        return hash;
    }
}
