using Behind.Common;
using Behind.Common.Modules;
using Behind.Core.Common.Configuration;
using Behind.Core.Database.Postgres;
using Behind.Core.Database.Sqlite;
using Behind.Core.WebApi;
using Behind.DatabaseMigrator.Domain;
using Behind.DatabaseMigrator.WebApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Tools;

public sealed class DatabaseMigratorCommandRunner(ModuleCatalog catalog) : IDatabaseMigratorCommand
{
    public async Task<int> RunAsync(
        DatabaseMigratorCommandRequest request,
        CancellationToken cancellationToken)
    {
        var configurationDirectory = Path.GetFullPath(request.ConfigurationDirectory);
        if (!Directory.Exists(configurationDirectory))
        {
            Console.Error.WriteLine($"Configuration directory does not exist: {configurationDirectory}");
            return 2;
        }

        var requiredConfigurationFiles = new[] { "database.json", "backend.json", "email.json" };
        var missingConfigurationFiles = requiredConfigurationFiles
            .Where(file => !File.Exists(Path.Combine(configurationDirectory, file)))
            .ToArray();
        if (missingConfigurationFiles.Length > 0)
        {
            Console.Error.WriteLine(
                $"Configuration directory is missing required files: {string.Join(", ", missingConfigurationFiles)}.");
            return 2;
        }

        if (!TryProvider(request.SourceProvider, out var sourceProvider)
            || !TryProvider(request.TargetProvider, out var targetProvider))
        {
            Console.Error.WriteLine("Both providers must be Sqlite or Postgres.");
            return 2;
        }

        if (!HasSingleConnectionValue(request.SourceKey, request.SourceConnectionString)
            || !HasSingleConnectionValue(request.TargetKey, request.TargetConnectionString))
        {
            Console.Error.WriteLine(
                "Specify exactly one source and one target, using either a ConnectionStrings key or a connection string.");
            return 2;
        }

        var sourceKey = request.SourceKey.Match(
            none: () => $"BehindMigratorSource-{Guid.NewGuid():N}",
            some: key => key);
        var targetKey = request.TargetKey.Match(
            none: () => $"BehindMigratorTarget-{Guid.NewGuid():N}",
            some: key => key);
        if (string.Equals(sourceKey, targetKey, StringComparison.Ordinal))
        {
            Console.Error.WriteLine("Source and target must use different connection keys.");
            return 2;
        }

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = [],
            ContentRootPath = configurationDirectory
        });
        foreach (var module in catalog.Modules)
        {
            builder.Services.AddSingleton(module);
        }

        var connectionStrings = new Dictionary<string, string?>();
        foreach (var connectionString in request.SourceConnectionString.AsEnumerable())
        {
            connectionStrings[$"ConnectionStrings:{sourceKey}"] = connectionString;
        }
        foreach (var connectionString in request.TargetConnectionString.AsEnumerable())
        {
            connectionStrings[$"ConnectionStrings:{targetKey}"] = connectionString;
        }
        builder.Configuration.AddInMemoryCollection(connectionStrings);

        var database = new DatabaseConfiguration(
            Some(ToProvider(targetProvider)),
            Some(new DatabaseKey(targetKey)));
        builder.AddCore(database);
        foreach (var module in catalog.Modules)
        {
            foreach (var moduleDatabase in module.Database.AsEnumerable())
            {
                foreach (var contextType in moduleDatabase.SqliteContext.AsEnumerable())
                {
                    database.RegisterSqliteModule(builder, module, contextType);
                }
                foreach (var contextType in moduleDatabase.PostgresContext.AsEnumerable())
                {
                    database.RegisterPostgresModule(builder, module, contextType);
                }
            }
        }

        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"{DatabaseConfiguration.SectionName}:Provider"] = targetProvider.ToString(),
            [$"{DatabaseConfiguration.SectionName}:Key"] = targetKey,
            [$"{DatabaseMigratorConfiguration.SectionName}:{nameof(DatabaseMigratorConfiguration.SourceKey)}"] = sourceKey,
            [$"{DatabaseMigratorConfiguration.SectionName}:{nameof(DatabaseMigratorConfiguration.TargetKey)}"] = targetKey,
            [$"{DatabaseMigratorConfiguration.SectionName}:{nameof(DatabaseMigratorConfiguration.SourceProvider)}"] = sourceProvider.ToString(),
            [$"{DatabaseMigratorConfiguration.SectionName}:{nameof(DatabaseMigratorConfiguration.TargetProvider)}"] = targetProvider.ToString()
        });

        await using var application = builder.Build();
        if (!application.Services.GetRequiredService<ModuleAvailability>()
                .IsEnabled(DatabaseMigratorModule.Descriptor.Key))
        {
            Console.Error.WriteLine("The database-migrator module is disabled.");
            return 2;
        }

        var migrator = application.Services.GetRequiredService<DatabaseMigrationService>();
        await migrator.StartAsync(cancellationToken);
        try
        {
            var completion = migrator.TryStartIncremental(cancellationToken).AsEnumerable().SingleOrDefault();
            if (completion is null)
            {
                Console.Error.WriteLine("Database migration could not be started.");
                return 1;
            }

            var (progress, cancelled) = await completion;
            if (cancelled)
            {
                Console.Error.WriteLine("Database migration was cancelled.");
                return 130;
            }

            if (progress.State != MigrationState.Succeeded)
            {
                foreach (var error in progress.Error.AsEnumerable())
                {
                    Console.Error.WriteLine(error);
                }
                if (!progress.Error.AsEnumerable().Any())
                {
                    Console.Error.WriteLine($"Database migration failed ({progress.State}).");
                }
                return 1;
            }

            Console.WriteLine($"Database migration succeeded. Rows copied: {progress.RowsCopied}.");
            return 0;
        }
        finally
        {
            await migrator.StopAsync(CancellationToken.None);
        }
    }

    private static bool HasSingleConnectionValue(Option<string> key, Option<string> connectionString)
    {
        var keys = key.AsEnumerable().ToArray();
        var connectionStrings = connectionString.AsEnumerable().ToArray();
        return keys.All(value => !string.IsNullOrWhiteSpace(value))
            && connectionStrings.All(value => !string.IsNullOrWhiteSpace(value))
            && (keys.Length == 1) != (connectionStrings.Length == 1);
    }

    private static bool TryProvider(string value, out DatabaseMigratorProvider provider)
    {
        if (string.Equals(value, nameof(DatabaseMigratorProvider.Sqlite), StringComparison.OrdinalIgnoreCase))
        {
            provider = DatabaseMigratorProvider.Sqlite;
            return true;
        }
        if (string.Equals(value, nameof(DatabaseMigratorProvider.Postgres), StringComparison.OrdinalIgnoreCase))
        {
            provider = DatabaseMigratorProvider.Postgres;
            return true;
        }

        provider = default;
        return false;
    }

    private static Provider ToProvider(DatabaseMigratorProvider provider) =>
        provider switch
        {
            DatabaseMigratorProvider.Sqlite => new Sqlite(),
            DatabaseMigratorProvider.Postgres => new Postgres(),
            _ => throw new ArgumentOutOfRangeException(nameof(provider))
        };
}
