using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace StoreOrderIntake.Intake;

/// <summary>
/// Consumes queued OMS messages with several parallel consumers. Messages for the same store and ship
/// date always go to the same partition, so they are handled in arrival order. Different stores and dates
/// run in parallel. Service Bus sessions do the same in Azure.
/// </summary>
public class IntakeWorker : BackgroundService
{
    private readonly Channel<OmsMessage>[] _partitions;
    private readonly IntakeProcessor _processor;
    private readonly ILogger<IntakeWorker> _logger;

    public IntakeWorker(IntakeProcessor processor, IOptions<IntakeOptions> options, ILogger<IntakeWorker> logger)
    {
        _processor = processor;
        _logger = logger;
        _partitions = Enumerable.Range(0, Math.Max(1, options.Value.Partitions))
            .Select(_ => Channel.CreateUnbounded<OmsMessage>())
            .ToArray();
    }

    public void Enqueue(OmsMessage message)
    {
        var key = $"{message.Payload?.StoreId}|{message.Payload?.ShipDate}";
        var partition = (int)((uint)key.GetHashCode() % (uint)_partitions.Length);
        _partitions[partition].Writer.TryWrite(message);
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(_partitions.Select(p => ConsumeAsync(p.Reader, stoppingToken)));

    private async Task ConsumeAsync(ChannelReader<OmsMessage> reader, CancellationToken stoppingToken)
    {
        await foreach (var message in reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await _processor.ProcessAsync(message, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // With a real broker the message would be retried and then dead-lettered.
                _logger.LogError(ex, "Failed to process message {MessageId}", message.MessageId);
            }
        }
    }
}
