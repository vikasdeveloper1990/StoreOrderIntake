using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Options;
using StoreOrderIntake.Models.Messages;
using StoreOrderIntake.Services;

namespace StoreOrderIntake.Workers;

/// <summary>
/// Reads the OMS messages (the file stands in for the OMS queue) and processes them with several parallel
/// consumers. Messages for the same store and ship date always go to the same partition, so they are
/// handled in arrival order. Different stores and dates run in parallel. Service Bus sessions do the same
/// in Azure.
/// </summary>
public class IntakeWorker(IOrderIntakeService intakeService, IOptions<IntakeOptions> options, ILogger<IntakeWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var partitions = Enumerable.Range(0, Math.Max(1, options.Value.Partitions))
            .Select(_ => Channel.CreateUnbounded<OmsMessage>())
            .ToArray();

        foreach (var message in await ReadMessagesAsync(stoppingToken))
            partitions[PartitionOf(message, partitions.Length)].Writer.TryWrite(message);

        foreach (var partition in partitions)
            partition.Writer.Complete();

        // Task.Run gives each partition its own thread. Without it the consumers would take turns, because
        // SQLite's async calls finish synchronously and an async method only yields at a real wait.
        await Task.WhenAll(partitions.Select(p => Task.Run(() => ConsumeAsync(p.Reader, stoppingToken), stoppingToken)));
    }

    private async Task<List<OmsMessage>> ReadMessagesAsync(CancellationToken ct)
    {
        var path = Path.Combine(AppContext.BaseDirectory, options.Value.MessagesFile);
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<List<OmsMessage>>(stream, JsonSerializerOptions.Web, ct) ?? [];
    }

    private static int PartitionOf(OmsMessage message, int partitionCount)
    {
        var key = $"{message.Payload?.StoreId}|{message.Payload?.ShipDate}";
        return (int)((uint)key.GetHashCode() % (uint)partitionCount);
    }

    private async Task ConsumeAsync(ChannelReader<OmsMessage> reader, CancellationToken stoppingToken)
    {
        await foreach (var message in reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await intakeService.ProcessAsync(message, stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // With a real broker the message would be retried and then dead-lettered.
                logger.LogError(ex, "Failed to process message {MessageId}", message.MessageId);
            }
        }
    }
}
