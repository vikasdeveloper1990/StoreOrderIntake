using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;

namespace StoreOrderIntake.Tests;

/// <summary>
/// Runs the whole app: it starts, replays the provided feed through the parallel worker, publishes
/// decisions, and serves the API.
/// </summary>
public class ApiTests : IClassFixture<ApiTests.App>
{
    private readonly App _app;

    public ApiTests(App app) => _app = app;

    public sealed class App : WebApplicationFactory<Program>, IAsyncLifetime
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), $"intake-api-{Guid.NewGuid():N}");

        public string DecisionsFile => Path.Combine(_folder, "decisions.jsonl");

        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            Directory.CreateDirectory(_folder);
            builder.UseSetting("ConnectionStrings:Intake", $"Data Source={Path.Combine(_folder, "intake.db")}");
            builder.UseSetting("Intake:DecisionsFile", DecisionsFile);
        }

        // Start the app, then wait until all 14 decisions from the provided feed are published.
        public Task InitializeAsync()
        {
            _ = Server;
            return WaitUntil(() => File.Exists(DecisionsFile) && File.ReadAllLines(DecisionsFile).Length >= 14);
        }

        async Task IAsyncLifetime.DisposeAsync()
        {
            await base.DisposeAsync();
            SqliteConnection.ClearAllPools();
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public async Task Capacity_shows_resolved_capacity_committed_load_and_deadlines()
    {
        var body = await _app.CreateClient().GetFromJsonAsync<JsonElement>("/stores/101/capacity/2026-11-23");

        Assert.Equal("Base", body.GetProperty("capacitySource").GetString());
        Assert.Equal(3, body.GetProperty("maxOrders").GetInt32());
        Assert.Equal(12, body.GetProperty("maxItems").GetInt32());
        Assert.Equal(3, body.GetProperty("committedOrders").GetInt32());
        Assert.Equal(10, body.GetProperty("committedItems").GetInt32());
        Assert.Equal(0, body.GetProperty("remainingOrders").GetInt32());
        Assert.Equal(2, body.GetProperty("remainingItems").GetInt32());

        var parcel = body.GetProperty("carriers")[0];
        Assert.Equal("PARCEL", parcel.GetProperty("carrier").GetString());
        Assert.Equal("2026-11-23T11:00:00-05:00", parcel.GetProperty("orderCutoffLocal").GetString());
        Assert.Equal("2026-11-23T16:00:00Z", parcel.GetProperty("orderCutoffUtc").GetString());
        Assert.Equal("2026-11-23T11:30:00-05:00", parcel.GetProperty("stagingDeadlineLocal").GetString());
        Assert.Equal("2026-11-23T16:30:00Z", parcel.GetProperty("stagingDeadlineUtc").GetString());
    }

    [Theory]
    [InlineData("/stores/245/capacity/2026-11-24", "ShutOff")]
    [InlineData("/stores/101/capacity/2026-11-27", "Override")]
    [InlineData("/stores/245/capacity/2026-11-30", "Base")]
    public async Task Capacity_shows_where_the_capacity_came_from(string url, string source)
    {
        var body = await _app.CreateClient().GetFromJsonAsync<JsonElement>(url);

        Assert.Equal(source, body.GetProperty("capacitySource").GetString());
    }

    [Fact]
    public async Task Carrier_on_a_blackout_date_is_unavailable()
    {
        var body = await _app.CreateClient().GetFromJsonAsync<JsonElement>("/stores/101/capacity/2026-11-26");

        Assert.False(body.GetProperty("carriers")[0].GetProperty("available").GetBoolean());
    }

    [Theory]
    [InlineData("/stores/999/capacity/2026-11-23", HttpStatusCode.NotFound)]
    [InlineData("/stores/101/capacity/not-a-date", HttpStatusCode.BadRequest)]
    [InlineData("/orders/O-NOPE", HttpStatusCode.NotFound)]
    public async Task Bad_requests(string url, HttpStatusCode expected)
    {
        Assert.Equal(expected, (await _app.CreateClient().GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Feed_results_are_stored_per_order()
    {
        var order = await _app.CreateClient().GetFromJsonAsync<JsonElement>("/orders/O-1003");

        Assert.Equal(2, order.GetProperty("version").GetInt32()); // v1 arrived later and was ignored
        Assert.Equal("Accepted", order.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Posted_message_is_processed()
    {
        var client = _app.CreateClient();
        var response = await client.PostAsJsonAsync("/messages", new
        {
            messageId = "m-api", type = "OrderCreated", orderId = "O-API", version = 1, sentAt = "2026-12-01T12:00:00Z",
            payload = new { storeId = "245", carrier = "PARCEL", shipDate = "2026-12-02", items = new[] { new { sku = "X", qty = 2 } } },
        });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        await WaitUntil(() => client.GetAsync("/orders/O-API").Result.IsSuccessStatusCode);
    }

    [Fact]
    public async Task Unreadable_message_is_a_bad_request()
    {
        var response = await _app.CreateClient().PostAsync("/messages",
            new StringContent("""{"messageId":"m-bad","version":"one"}""", System.Text.Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException();
            await Task.Delay(100);
        }
    }
}
