namespace Behind.Common.Database.Modules;

public interface IModuleMigrator
{
    string Module { get; }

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
