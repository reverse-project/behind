using System.Security.Claims;
using Behind.Common;
using Behind.Common.WebApi;
using Behind.DatabaseMigrator.Domain;
using Behind.DatabaseMigrator.WebApi;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Scheduling;

public sealed class DatabaseMigratorScheduledAction(DatabaseMigrationService migrator) : IScheduledAction
{
    public const string ActionKey = "database-migrator.incremental";

    public ScheduledActionDescriptor Descriptor =>
        new(ActionKey, "schedules.databaseMigrator.incremental", []);

    public Task<IReadOnlyList<ScheduledActionOption>> Options(
        ClaimsPrincipal user,
        string parameter,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ScheduledActionOption>>([]);

    public Task<Option<string>> Validate(
        ClaimsPrincipal user,
        IReadOnlyDictionary<string, string> parameters,
        CancellationToken cancellationToken) =>
        Task.FromResult<Option<string>>(None);

    public async Task<ScheduledActionResult> Run(
        ScheduledActionInvocation invocation,
        CancellationToken cancellationToken)
    {
        if (!migrator.TryStartIncremental())
        {
            return new ScheduledActionResult(false, "Database migration is already running.", None);
        }

        while (!cancellationToken.IsCancellationRequested)
        {
            var progress = migrator.Progress;
            if (progress.State == MigrationState.Succeeded)
            {
                return new ScheduledActionResult(true,
                    $"Copied {progress.RowsCopied} incremental database row(s).", None);
            }

            if (progress.State is MigrationState.Aborted or MigrationState.Failed)
            {
                return progress.State == MigrationState.Aborted
                    ? new ScheduledActionResult(false, "Database migration was aborted.", None)
                    : new ScheduledActionResult(false, "Database migration failed.", None);
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
        }

        return new ScheduledActionResult(false, "Database migration was cancelled.", None);
    }
}
