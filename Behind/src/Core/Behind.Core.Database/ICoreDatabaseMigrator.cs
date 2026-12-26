namespace Behind.Core.Database;

public interface ICoreDatabaseMigrator
{
    string ProviderName { get; }

    Task<IReadOnlyList<string>> PendingMigrationsAsync(CancellationToken cancellationToken = default);

    Task MigrateAsync(CancellationToken cancellationToken = default);

    IReadOnlyList<string> MigrationsAsync(string connectionString);

    Task<IReadOnlyList<string>> AppliedMigrationsAsync(
        string connectionString,
        CancellationToken cancellationToken = default);

    Task MigrateToAsync(
        string connectionString,
        string targetMigration,
        CancellationToken cancellationToken = default);
}
