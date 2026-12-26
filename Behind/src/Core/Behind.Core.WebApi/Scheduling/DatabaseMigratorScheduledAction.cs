using System.Security.Claims;
using Behind.Common;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.DatabaseMigrator.Domain;
using Behind.DatabaseMigrator.WebApi;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Scheduling;

public sealed class DatabaseMigratorScheduledAction(
    DatabaseMigrationService migrator,
    ModuleAvailability availability) : IScheduledAction
{
    public const string ActionKey = "database-migrator.incremental";

    public static ScheduledActionDescriptor ActionDescriptor { get; } =
        new(ActionKey, "schedules.databaseMigrator.incremental", []);

    public ScheduledActionDescriptor Descriptor => ActionDescriptor;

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
        if (!availability.IsEnabled(DatabaseMigratorModule.Descriptor.Key))
        {
            return new ScheduledActionResult(false, "Database migration module is disabled.", None);
        }

        return await migrator.TryStartIncremental(cancellationToken).Match(
            () => Task.FromResult(new ScheduledActionResult(false, "Database migration is already running.", None)),
            async completion =>
            {
                var (progress, cancelled) = await completion;
                if (cancelled)
                {
                    return new ScheduledActionResult(false, "Database migration was cancelled.", None);
                }

                return progress.State switch
                {
                    MigrationState.Succeeded => new ScheduledActionResult(
                        true, $"Copied {progress.RowsCopied} incremental database row(s).", None),
                    MigrationState.Aborted => new ScheduledActionResult(
                        false, "Database migration was aborted.", None),
                    _ => new ScheduledActionResult(false, "Database migration failed.", None)
                };
            });
    }
}
