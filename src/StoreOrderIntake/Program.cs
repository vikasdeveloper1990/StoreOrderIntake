using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StoreOrderIntake;
using StoreOrderIntake.Configuration;
using StoreOrderIntake.Data;
using StoreOrderIntake.Intake;
using StoreOrderIntake.Rules;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<IntakeOptions>(builder.Configuration.GetSection("Intake"));
builder.Services.AddSingleton(sp =>
    CapacityConfig.Load(Path.Combine(AppContext.BaseDirectory, sp.GetRequiredService<IOptions<IntakeOptions>>().Value.CapacityConfigFile)));
builder.Services.AddSingleton<OrderEvaluator>();
builder.Services.AddDbContextFactory<IntakeDbContext>(o => o.UseSqlite(builder.Configuration.GetConnectionString("Intake")));
builder.Services.AddSingleton<IntakeProcessor>();
builder.Services.AddSingleton<IntakeWorker>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<IntakeWorker>());
builder.Services.AddSingleton<DecisionPublisher>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<DecisionPublisher>());
builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();

var app = builder.Build();

await PrepareAsync(app);

app.MapOpenApi();
app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "Store Order Intake"));
app.MapControllers();

app.Run();

// Creates the database and queues the provided OMS messages, in arrival order.
static async Task PrepareAsync(WebApplication app)
{
    var options = app.Services.GetRequiredService<IOptions<IntakeOptions>>().Value;

    await using (var db = await app.Services.GetRequiredService<IDbContextFactory<IntakeDbContext>>().CreateDbContextAsync())
    {
        if (options.ResetDatabaseOnStartup)
            await db.Database.EnsureDeletedAsync();
        await db.Database.EnsureCreatedAsync();
    }

    var json = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, options.MessagesFile));
    var worker = app.Services.GetRequiredService<IntakeWorker>();
    foreach (var message in JsonSerializer.Deserialize<List<OmsMessage>>(json, JsonSerializerOptions.Web)!)
        worker.Enqueue(message);
}

public partial class Program; // for WebApplicationFactory in tests
