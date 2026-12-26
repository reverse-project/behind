using Behind.DatabaseMigrator.Domain;

namespace Behind.DatabaseMigrator.WebApi;

public interface IDatabaseMigrationOperation
{
    Task ExecuteAsync(IProgress<MigrationProgress> progress, bool incremental, CancellationToken cancellationToken);
}
