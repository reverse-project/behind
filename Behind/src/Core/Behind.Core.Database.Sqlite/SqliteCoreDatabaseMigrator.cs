using Behind.Common.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.Core.Database.Sqlite;

public sealed class SqliteCoreDatabaseMigrator(CoreContextSqlite context, IServiceProvider services)
    : ICoreDatabaseMigrator
{
    public string ProviderName => context.Database.ProviderName
        ?? throw new InvalidOperationException("The core database provider is not configured.");

    public async Task<IReadOnlyList<string>> PendingMigrationsAsync(CancellationToken cancellationToken = default) =>
        (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();

    public Task MigrateAsync(CancellationToken cancellationToken = default) =>
        context.MigrateWithVfsAsync(services.GetRequiredService<IContentStore>(), cancellationToken);

    public IReadOnlyList<string> MigrationsAsync(string connectionString)
    {
        context.Database.SetConnectionString(connectionString);
        return context.Database.GetMigrations().ToList();
    }

    public async Task<IReadOnlyList<string>> AppliedMigrationsAsync(
        string connectionString,
        CancellationToken cancellationToken = default)
    {
        context.Database.SetConnectionString(connectionString);
        return (await context.Database.GetAppliedMigrationsAsync(cancellationToken)).ToList();
    }

    public Task MigrateToAsync(
        string connectionString,
        string targetMigration,
        CancellationToken cancellationToken = default)
    {
        context.Database.SetConnectionString(connectionString);
        return context.MigrateToWithVfsAsync(
            services.GetRequiredService<IContentStore>(),
            targetMigration,
            cancellationToken);
    }
}
