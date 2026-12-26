using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Behind.Core.Database.Postgres;

public sealed class PostgresCoreDatabaseMigrator(CoreContextPostgres context) : ICoreDatabaseMigrator
{
    public string ProviderName => context.Database.ProviderName
        ?? throw new InvalidOperationException("The core database provider is not configured.");

    public async Task<IReadOnlyList<string>> PendingMigrationsAsync(CancellationToken cancellationToken = default) =>
        (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();

    public Task MigrateAsync(CancellationToken cancellationToken = default) =>
        context.Database.MigrateAsync(cancellationToken);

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
        return context.GetService<IMigrator>().MigrateAsync(targetMigration, cancellationToken);
    }
}
