using Behind.Common.Configuration;
using Behind.Common.Database.Modules;
using Behind.Core.Common.Configuration;
using Behind.Operator.Common;
using Behind.Operator.Database.Postgres;
using Behind.Operator.Database.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PostgresProvider = Behind.Core.Common.Configuration.Postgres;
using SqliteProvider = Behind.Core.Common.Configuration.Sqlite;

namespace Behind.Operator.Database.Migrator;

public static class HostApplicationBuilderExtensions
{
    extension(HostApplicationBuilder builder)
    {
        public HostApplicationBuilder AddOperatorMigrator()
        {
            var database = builder.Configuration.GetSection(DatabaseConfiguration.SectionName)
                .GetOptionAware<DatabaseConfiguration>()
                ?? throw new InvalidDataException("Database configuration is required.");
            var provider = database.Provider.Match<Provider>(
                () => throw new InvalidDataException("Database:Provider is required."), value => value);
            var key = database.Key.Match(
                () => throw new InvalidDataException("Database:Key is required."), value => value.Value);
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new InvalidDataException("Database:Key must not be empty.");
            }
            var connection = builder.Configuration.GetConnectionString(key);
            if (string.IsNullOrWhiteSpace(connection))
            {
                throw new InvalidDataException($"ConnectionStrings:{key} is required.");
            }

            if (provider is SqliteProvider)
            {
                builder.Services.AddDbContext<OperatorContextSqlite>(options =>
                    options.UseSqlite(connection, sqlite =>
                        sqlite.MigrationsHistoryTable(OperatorDatabase.Module.MigrationsHistoryTable)));
                builder.Services.AddModuleMigrator<OperatorContextSqlite>(OperatorModuleNames.Key);
            }
            else if (provider is PostgresProvider)
            {
                builder.Services.AddDbContext<OperatorContextPostgres>(options =>
                    options.UseNpgsql(connection, postgres =>
                        postgres.MigrationsHistoryTable(OperatorDatabase.Module.MigrationsHistoryTable)));
                builder.Services.AddModuleMigrator<OperatorContextPostgres>(OperatorModuleNames.Key);
            }
            else
            {
                throw new InvalidDataException("The Operator migrator requires Sqlite or Postgres.");
            }
            return builder;
        }
    }
}
