using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using StoreOrderIntake.Domain.Configuration;
using StoreOrderIntake.Domain.Decisions;
using StoreOrderIntake.Infrastructure.Intake;
using StoreOrderIntake.Infrastructure.Persistence;
using StoreOrderIntake.Infrastructure.Publishing;
using StoreOrderIntake.Infrastructure.Queries;

namespace StoreOrderIntake.Infrastructure;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddStoreOrderIntake(this IServiceCollection services, IConfiguration configuration)
    {
        services.Configure<IntakeOptions>(configuration.GetSection(IntakeOptions.Section));
        services.AddSingleton(TimeProvider.System);

        services.AddSingleton(sp => CapacityConfigLoader.LoadFromFile(
            PathResolver.FromBaseDirectory(sp.GetRequiredService<IOptions<IntakeOptions>>().Value.CapacityConfigPath)));
        services.AddSingleton(sp => new OrderDecisionEngine(sp.GetRequiredService<CapacityConfig>()));

        services.AddDbContextFactory<IntakeDbContext>((sp, db) =>
        {
            var opts = sp.GetRequiredService<IOptions<IntakeOptions>>().Value;
            var env = sp.GetRequiredService<IHostEnvironment>();
            db.UseSqlite(ResolveConnectionString(opts.ConnectionString, env.ContentRootPath));
        });

        services.AddSingleton<OutboxSignal>();
        services.AddSingleton<IntakeProcessor>();
        services.AddSingleton<CapacityQueryService>();
        services.AddSingleton(sp => new IntakeQueue(sp.GetRequiredService<IOptions<IntakeOptions>>().Value.Partitions));

        services.AddSingleton<InMemoryDecisionBus>();
        services.AddSingleton<IDecisionPublisher>(sp => sp.GetRequiredService<InMemoryDecisionBus>());
        services.AddSingleton<IDecisionPublisher>(sp =>
        {
            var path = sp.GetRequiredService<IOptions<IntakeOptions>>().Value.DecisionsFilePath;
            return string.IsNullOrWhiteSpace(path)
                ? new NullDecisionPublisher()
                : new JsonLinesFileDecisionPublisher(Path.GetFullPath(path, sp.GetRequiredService<IHostEnvironment>().ContentRootPath));
        });

        // Hosted services start in registration order. The schema must exist before anything consumes.
        services.AddHostedService<DatabaseInitializer>();
        services.AddSingleton<OutboxDispatcher>();
        services.AddHostedService(sp => sp.GetRequiredService<OutboxDispatcher>());
        services.AddHostedService<IntakeWorker>();
        services.AddHostedService<SeedMessageLoader>();

        return services;
    }

    internal static string ResolveConnectionString(string connectionString, string contentRoot)
    {
        var builder = new SqliteConnectionStringBuilder(connectionString);
        if (builder.DataSource is { Length: > 0 } ds && ds != ":memory:" && !Path.IsPathRooted(ds))
            builder.DataSource = Path.GetFullPath(ds, contentRoot);
        return builder.ToString();
    }
}

public static class PathResolver
{
    public static string FromBaseDirectory(string path) => Path.GetFullPath(path, AppContext.BaseDirectory);
}

internal sealed class NullDecisionPublisher : IDecisionPublisher
{
    public Task PublishAsync(DecisionEvent decision, CancellationToken ct) => Task.CompletedTask;
}
