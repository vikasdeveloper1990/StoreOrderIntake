using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StoreOrderIntake;
using StoreOrderIntake.Data;
using StoreOrderIntake.Models.Config;
using StoreOrderIntake.Rules;
using StoreOrderIntake.Services;
using StoreOrderIntake.Workers;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<IntakeOptions>(builder.Configuration.GetSection("Intake"));
builder.Services.AddSingleton(sp =>
    CapacityConfig.Load(Path.Combine(AppContext.BaseDirectory, sp.GetRequiredService<IOptions<IntakeOptions>>().Value.CapacityConfigFile)));
builder.Services.AddDbContextFactory<IntakeDbContext>(o => o.UseSqlite(builder.Configuration.GetConnectionString("Intake")));

builder.Services.AddSingleton<OrderEvaluator>();
builder.Services.AddSingleton<IOrderIntakeService, OrderIntakeService>();
builder.Services.AddSingleton<ICapacityService, CapacityService>();
builder.Services.AddSingleton<IDecisionPublisher, FileDecisionPublisher>();

builder.Services.AddHostedService<IntakeWorker>();
builder.Services.AddHostedService<OutboxWorker>();

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();

var app = builder.Build();

await CreateDatabaseAsync(app);

app.MapOpenApi();
app.UseSwaggerUI(o => o.SwaggerEndpoint("/openapi/v1.json", "Store Order Intake"));
app.MapControllers();

app.Run();

static async Task CreateDatabaseAsync(WebApplication app)
{
    var options = app.Services.GetRequiredService<IOptions<IntakeOptions>>().Value;
    await using var db = await app.Services.GetRequiredService<IDbContextFactory<IntakeDbContext>>().CreateDbContextAsync();

    if (options.ResetDatabaseOnStartup)
    {
        await db.Database.EnsureDeletedAsync();
        // The published decisions belong to the old database. On a fresh clone the out folder doesn't exist yet.
        var decisionsFile = Path.GetFullPath(options.DecisionsFile);
        if (File.Exists(decisionsFile))
            File.Delete(decisionsFile);
    }
    await db.Database.EnsureCreatedAsync();
}

public partial class Program; // for WebApplicationFactory in tests
