using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using StoreOrderIntake.Tests.Golden;

namespace StoreOrderIntake.Tests.Api;

/// <summary>
/// Boots the real host: database initializer, seed loader, partitioned worker, outbox dispatcher and API.
/// Waits for the provided feed to be processed, then checks it through HTTP.
/// </summary>
public sealed class ApiTests : IClassFixture<ApiTests.SeededApp>
{
    private readonly HttpClient _client;

    public ApiTests(SeededApp app) => _client = app.Client;

    public sealed class SeededApp : IAsyncLifetime
    {
        private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"intake-api-{Guid.NewGuid():N}.db");
        private WebApplicationFactory<Program> _factory = null!;
        public HttpClient Client { get; private set; } = null!;

        public async Task InitializeAsync()
        {
            _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b =>
            {
                b.UseSetting("Intake:ConnectionString", $"Data Source={_dbPath}");
                b.UseSetting("Intake:DecisionsFilePath", "");
                b.UseSetting("Intake:Partitions", "4");
            });
            Client = _factory.CreateClient();

            // 16 deliveries, 14 decisions (1 duplicate and 1 stale publish nothing).
            await WaitUntilAsync(async () =>
                (await Client.GetFromJsonAsync<JsonElement[]>("/intake/log"))!.Length >= 16 &&
                (await Client.GetFromJsonAsync<JsonElement[]>("/decisions"))!.Length >= 14);
        }

        public async Task DisposeAsync()
        {
            await _factory.DisposeAsync();
            SqliteConnection.ClearAllPools();
            foreach (var s in new[] { "", "-wal", "-shm" })
                try { File.Delete(_dbPath + s); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task Partitioned_concurrent_intake_produces_the_golden_outcomes()
    {
        var log = (await _client.GetFromJsonAsync<JsonElement[]>("/intake/log"))!;

        // Lanes interleave, so compare as a multiset. Within one store and date, arrival order is preserved.
        var actual = log.Select(Row).OrderBy(x => x).ToList();
        var expected = GoldenExpectations.Outcomes
            .Select(e => $"{e.MessageId}|{e.OrderId}|{e.Outcome}|{string.Join(",", e.Reasons)}").OrderBy(x => x).ToList();
        Assert.Equal(expected, actual);

        static string Row(JsonElement r) =>
            $"{r.GetProperty("messageId").GetString()}|{r.GetProperty("orderId").GetString()}|{r.GetProperty("outcome").GetString()}|" +
            string.Join(",", r.GetProperty("reasonCodes").EnumerateArray().Select(c => c.GetString()));
    }

    [Fact]
    public async Task Capacity_endpoint_returns_resolved_capacity_load_and_carrier_deadlines()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>("/stores/101/capacity/2026-11-23");

        Assert.Equal("Base", body.GetProperty("capacity").GetProperty("source").GetString());
        Assert.Equal(3, body.GetProperty("capacity").GetProperty("maxOrders").GetInt32());
        Assert.Equal(12, body.GetProperty("capacity").GetProperty("maxItems").GetInt32());
        Assert.Equal(3, body.GetProperty("committed").GetProperty("orders").GetInt32());
        Assert.Equal(10, body.GetProperty("committed").GetProperty("items").GetInt32());
        Assert.Equal(0, body.GetProperty("remaining").GetProperty("orders").GetInt32());
        Assert.Equal(2, body.GetProperty("remaining").GetProperty("items").GetInt32());

        var carriers = body.GetProperty("carriers").EnumerateArray().ToDictionary(c => c.GetProperty("carrierCode").GetString()!);
        var parcel = carriers["PARCEL"];
        Assert.Equal("2026-11-23T11:00:00-05:00", parcel.GetProperty("orderCutoff").GetProperty("local").GetString());
        Assert.Equal("2026-11-23T16:00:00Z", parcel.GetProperty("orderCutoff").GetProperty("utc").GetString());
        Assert.Equal("2026-11-23T11:30:00-05:00", parcel.GetProperty("stagingDeadline").GetProperty("local").GetString());
        Assert.Equal("2026-11-23T19:00:00Z", carriers["LASTMILE"].GetProperty("orderCutoff").GetProperty("utc").GetString());
    }

    [Theory]
    [InlineData("245", "2026-11-24", "ShutOff", 0)]
    [InlineData("101", "2026-11-27", "Override", 5)]
    [InlineData("245", "2026-11-30", "Base", 4)]
    public async Task Capacity_endpoint_reports_where_capacity_came_from(string store, string date, string source, int maxOrders)
    {
        var capacity = (await _client.GetFromJsonAsync<JsonElement>($"/stores/{store}/capacity/{date}")).GetProperty("capacity");

        Assert.Equal(source, capacity.GetProperty("source").GetString());
        Assert.Equal(maxOrders, capacity.GetProperty("maxOrders").GetInt32());
    }

    [Fact]
    public async Task Carrier_on_blackout_date_is_shown_unavailable()
    {
        var body = await _client.GetFromJsonAsync<JsonElement>("/stores/101/capacity/2026-11-26");
        var parcel = body.GetProperty("carriers").EnumerateArray().Single(c => c.GetProperty("carrierCode").GetString() == "PARCEL");

        Assert.False(parcel.GetProperty("available").GetBoolean());
    }

    [Fact]
    public async Task Unknown_store_is_404_and_bad_date_is_400()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/stores/999/capacity/2026-11-23")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.GetAsync("/stores/101/capacity/23-11-2026")).StatusCode);
    }

    [Fact]
    public async Task Posted_message_is_processed_and_published()
    {
        var message = new
        {
            messageId = "m-api-1", type = "OrderCreated", orderId = "O-API-1", version = 1, sentAt = "2026-12-01T12:00:00Z",
            payload = new { storeId = "245", carrier = "PARCEL", shipDate = "2026-12-02", items = new[] { new { sku = "X", qty = 2 } } },
        };

        var response = await _client.PostAsJsonAsync("/messages", message);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        await WaitUntilAsync(async () => (await _client.GetAsync("/orders/O-API-1")).IsSuccessStatusCode);
        var order = await _client.GetFromJsonAsync<JsonElement>("/orders/O-API-1");
        Assert.Equal("Accepted", order.GetProperty("status").GetString());

        await WaitUntilAsync(async () => (await _client.GetFromJsonAsync<JsonElement[]>("/decisions"))!
            .Any(d => d.GetProperty("orderId").GetString() == "O-API-1"));
    }

    [Fact]
    public async Task Unreadable_message_is_rejected_with_400()
    {
        var response = await _client.PostAsync("/messages",
            new StringContent("""{"messageId":"m-bad","version":"not-a-number"}""", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, int timeoutSeconds = 20)
    {
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
        while (!await condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("Condition not met in time.");
            await Task.Delay(100);
        }
    }
}
