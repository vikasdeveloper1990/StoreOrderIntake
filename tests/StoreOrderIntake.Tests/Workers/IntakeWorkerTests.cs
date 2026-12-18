using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StoreOrderIntake.Models.Domain;
using StoreOrderIntake.Models.Messages;
using StoreOrderIntake.Services;
using StoreOrderIntake.Workers;

namespace StoreOrderIntake.Tests.Workers;

public class IntakeWorkerTests
{
    [Fact]
    public async Task Partitions_run_in_parallel_and_keep_arrival_order_per_store_and_date()
    {
        // 20 store/date keys with 3 versions each, in arrival order. With 4 partitions, several partitions get work.
        var messages = Enumerable.Range(1, 3)
            .SelectMany(version => Enumerable.Range(1, 20).Select(store => new OmsMessage
            {
                MessageId = $"m-{store}-{version}",
                OrderId = $"O-{store}",
                Version = version,
                Payload = new OmsPayload { StoreId = store.ToString(), ShipDate = "2026-11-23" },
            }))
            .ToList();

        var file = Path.Combine(Path.GetTempPath(), $"messages-{Guid.NewGuid():N}.json");
        await File.WriteAllTextAsync(file, JsonSerializer.Serialize(messages, JsonSerializerOptions.Web));

        try
        {
            var service = new SlowSynchronousService();
            var worker = new IntakeWorker(service, Options.Create(new IntakeOptions { MessagesFile = file, Partitions = 4 }),
                NullLogger<IntakeWorker>.Instance);

            await worker.StartAsync(CancellationToken.None);
            await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(30));

            Assert.Equal(messages.Count, service.Processed.Count);
            Assert.True(service.MaxInFlight > 1, $"partitions did not overlap (max in flight was {service.MaxInFlight})");

            foreach (var store in service.Processed.GroupBy(m => m.Payload!.StoreId))
                Assert.Equal([1, 2, 3], store.Select(m => m.Version!.Value));
        }
        finally
        {
            File.Delete(file);
        }
    }

    /// <summary>
    /// Completes synchronously, like the SQLite provider's async calls, so the worker must start the partitions
    /// on separate threads for them to overlap.
    /// </summary>
    private class SlowSynchronousService : IOrderIntakeService
    {
        private readonly Lock gate = new();
        private int inFlight;

        public ConcurrentQueue<OmsMessage> Processed { get; } = new();
        public int MaxInFlight { get; private set; }

        public Task<IntakeResult> ProcessAsync(OmsMessage message, CancellationToken ct = default)
        {
            lock (gate) MaxInFlight = Math.Max(MaxInFlight, ++inFlight);

            Thread.Sleep(20);
            Processed.Enqueue(message);

            lock (gate) inFlight--;

            return Task.FromResult(new IntakeResult(message.MessageId, message.OrderId, IntakeOutcome.Accepted, []));
        }
    }
}
