using Behind.Common;

namespace Behind.DatabaseMigrator.Domain;

public enum MigrationState
{
    Idle,
    Queued,
    Running,
    Aborting,
    Succeeded,
    Aborted,
    Failed
}

public sealed record MigrationProgress(MigrationState State, string Stage, long RowsCopied, Option<string> Error = default);

public sealed class DatabaseMigrationException : Exception
{
    public DatabaseMigrationException(string message) : base(message) { }

    public DatabaseMigrationException(string message, Exception innerException) : base(message, innerException) { }
}
