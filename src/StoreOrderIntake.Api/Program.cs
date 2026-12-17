using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using StoreOrderIntake.Infrastructure;
using StoreOrderIntake.Infrastructure.Intake;
using StoreOrderIntake.Infrastructure.Messaging;
using StoreOrderIntake.Infrastructure.Persistence;
using StoreOrderIntake.Infrastructure.Publishing;
using StoreOrderIntake.Infrastructure.Queries;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddStoreOrderIntake(builder.Configuration);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseExceptionHandler();
app.MapOpenApi(); // GET /openapi/v1.json

app.MapGet("/", () => Results.Ok(new
{
    service = "Store Order Intake",
    endpoints = new[]
    {
        "GET  /stores/{storeId}/capacity/{date}   e.g. /stores/101/capacity/2026-11-23",
        "POST /messages                           one OMS message or an array, queued for intake",
        "GET  /orders/{orderId}                   latest version and decision",
        "GET  /intake/log                         outcome of every delivered message",
        "GET  /decisions                          published OrderAccepted / OrderRejected events",
        "GET  /openapi/v1.json",
    },
})).ExcludeFromDescription();

app.MapGet("/stores/{storeId}/capacity/{date}", async (string storeId, string date, CapacityQueryService query, CancellationToken ct) =>
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var shipDate))
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Invalid date", detail: "Use yyyy-MM-dd.");

        var view = await query.GetAsync(storeId, shipDate, ct);
        return view is null
            ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Unknown store", detail: $"Store '{storeId}' is not configured.")
            : Results.Ok(view);
    })
    .WithName("GetStoreCapacity")
    .WithSummary("Resolved capacity, its source, committed load, remaining capacity and carrier deadlines (local and UTC).")
    .Produces<CapacityView>()
    .ProducesProblem(StatusCodes.Status400BadRequest)
    .ProducesProblem(StatusCodes.Status404NotFound);

app.MapPost("/messages", async (JsonElement body, IntakeQueue queue, CancellationToken ct) =>
    {
        var elements = body.ValueKind == JsonValueKind.Array ? body.EnumerateArray().ToList() : [body];
        var parsed = elements.Select(e => (Message: OmsMessageParser.TryParse(e, out var error), Error: error)).ToList();

        var errors = parsed.Where(p => p.Message is null).Select(p => p.Error).ToList();
        if (errors.Count > 0)
            return Results.Problem(statusCode: StatusCodes.Status400BadRequest, title: "Unreadable message", detail: string.Join(" | ", errors));

        foreach (var (message, _) in parsed)
            await queue.EnqueueAsync(message!, ct);

        return Results.Accepted("/intake/log", new { queued = parsed.Count });
    })
    .WithName("EnqueueMessages")
    .WithSummary("Simulates OMS: queues one message or an array of messages for asynchronous intake.");

app.MapGet("/orders/{orderId}", async (string orderId, IDbContextFactory<IntakeDbContext> dbFactory, CancellationToken ct) =>
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var order = await db.Orders.AsNoTracking().FirstOrDefaultAsync(o => o.OrderId == orderId, ct);
        return order is null
            ? Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Unknown order")
            : Results.Ok(new
            {
                order.OrderId,
                order.Version,
                order.StoreId,
                order.Carrier,
                order.ShipDate,
                order.ItemCount,
                Items = JsonDocument.Parse(order.ItemsJson).RootElement,
                order.Status,
                ReasonCodes = Split(order.ReasonCodes),
                order.LastMessageId,
                order.DecidedAt,
            });
    })
    .WithName("GetOrder");

app.MapGet("/intake/log", async (IDbContextFactory<IntakeDbContext> dbFactory, CancellationToken ct) =>
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var rows = await db.IntakeLog.AsNoTracking().OrderBy(l => l.Id).ToListAsync(ct);
        return rows.Select(r => new
        {
            r.Id, r.MessageId, r.OrderId, r.Version, r.Outcome, ReasonCodes = Split(r.ReasonCodes), r.Note, r.ProcessedAtUtc,
        });
    })
    .WithName("GetIntakeLog");

app.MapGet("/decisions", (InMemoryDecisionBus bus) => bus.Snapshot()).WithName("GetPublishedDecisions");

app.Run();

static string[] Split(string codes) => codes.Length == 0 ? [] : codes.Split(',');

/// <summary>Exposed for WebApplicationFactory in tests.</summary>
public partial class Program;
