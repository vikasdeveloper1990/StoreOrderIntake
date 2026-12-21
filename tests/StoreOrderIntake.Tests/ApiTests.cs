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
            return WaitUntil(() => File.Exists(DecisionsFile) && CountPublishedLines() >= 14);
        }

        // The outbox worker may be appending while we poll, so share the file with the writer instead of
        // File.ReadAllLines, which on Windows fails with an IOException while the file is open for writing.
        private int CountPublishedLines()
        {
            using var stream = new FileStream(DecisionsFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            var count = 0;
            while (reader.ReadLine() is not null) count++;
            return count;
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
    public async Task Bad_requests(string url, HttpStatusCode expected)
    {
        Assert.Equal(expected, (await _app.CreateClient().GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task OpenApi_document_lists_the_capacity_endpoint()
    {
        var document = await _app.CreateClient().GetStringAsync("/openapi/v1.json");

        Assert.Contains("/stores/{storeId}/capacity/{date}", document);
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
