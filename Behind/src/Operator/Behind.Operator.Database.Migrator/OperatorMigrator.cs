using Behind.Common.Database.Modules;
using Behind.Common.Logging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Behind.Operator.Database.Migrator;

public static class OperatorMigrator
{
    public static async Task RunAsync(string[] args, CancellationToken cancellationToken = default)
    {
        var builder = Host.CreateApplicationBuilder(args);
        var config = builder.Configuration["config"] ?? "database.json";
        builder.Configuration.AddJsonFile(Path.GetFullPath(config), optional: false, reloadOnChange: false)
            .AddEnvironmentVariables()
            .AddCommandLine(args);
        using var host = builder.AddOperatorMigrator().Build();
        await host.StartAsync(cancellationToken);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping);
        try
        {
            await using var scope = host.Services.CreateAsyncScope();
            var migrator = scope.ServiceProvider.GetRequiredService<IModuleMigrator>();
            var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("OperatorMigrator");
            var pending = await migrator.PendingMigrationsAsync(stopping.Token);
            logger.LogInformation("Applying {PendingMigrationCount} pending {Module} migrations",
                () => [pending.Count, migrator.Module]);
            await migrator.MigrateAsync(stopping.Token);
            logger.LogInformation("Operator database migrations applied");
        }
        finally
        {
            await host.StopAsync(CancellationToken.None);
        }
    }
}
