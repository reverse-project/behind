namespace Behind.DatabaseMigrator.Domain;

public enum DatabaseMigratorProvider
{
    Sqlite,
    Postgres
}

public sealed record IncrementalMigrationMapping(string Table, string SequenceColumn)
{
    public IncrementalMigrationMapping() : this(string.Empty, string.Empty)
    {
    }
}

public sealed record DatabaseMigratorConfiguration
{
    public const string SectionName = "DatabaseMigrator";

    public string SourceKey { get; init; } = string.Empty;

    public string TargetKey { get; init; } = string.Empty;

    public DatabaseMigratorProvider SourceProvider { get; init; } = DatabaseMigratorProvider.Sqlite;

    public DatabaseMigratorProvider TargetProvider { get; init; } = DatabaseMigratorProvider.Sqlite;

    public bool IncrementalEnabled { get; init; }

    public IReadOnlyList<IncrementalMigrationMapping> IncrementalMappings { get; init; } = [];

    public IReadOnlyList<string> ExcludedMigrationHistories { get; init; } = [];

    public IReadOnlyList<string> ExcludedTables { get; init; } = [];

    public IReadOnlyDictionary<string, string> MigrationEquivalences { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);
}
