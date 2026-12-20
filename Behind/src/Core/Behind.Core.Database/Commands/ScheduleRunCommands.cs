using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.Queries;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Database.Commands;

public sealed class ScheduleRunCommands(AbstractCoreContext context)
    : VersionedCommands<ScheduleRun, IScheduleRunCommands.ScheduleRunDraft>(context), IScheduleRunCommands
{
    public const string InvalidReason = "invalid";

    public async Task Notify(Guid runId, CancellationToken cancellationToken = default)
    {
        var run = await context.ScheduleRuns.LatestOf(context.ScheduleRuns).OfKey(runId)
            .SingleAsync(cancellationToken);
        if (run.Status == ScheduleRunStatus.Running)
        {
            return;
        }
        var scheduleId = context.Entry(run).Property<Guid>(ScheduleRunConfiguration.ScheduleIdProperty).CurrentValue;
        var found = await new ScheduleQueries(context).Find(scheduleId, DeletionState.Active, cancellationToken);
        await found.Match(
            () => Task.CompletedTask,
            async schedule =>
            {
                if (!schedule.Notify.Wants(run.Status == ScheduleRunStatus.Succeeded))
                {
                    return;
                }
                var recipients = await new ScheduleParticipantQueries(context).UserIds(schedule.Participants, cancellationToken);
                await new NotificationStore(context).RaiseMany(recipients.Select(recipient => new ModuleNotification(
                        "core", $"schedule-run:{runId}", "notifications.scheduleRun", run.Link ?? "#/manage/schedules/runs",
                        Some(recipient), None)), cancellationToken);
            });
    }

    protected override ScheduleRun Build(IScheduleRunCommands.ScheduleRunDraft draft) =>
        new(
            Truncate(draft.ScheduleName, Schedule.MaxNameLength),
            Truncate(draft.Action, Schedule.MaxActionLength),
            draft.ScheduledFor,
            draft.StartedAt,
            draft.FinishedAt.ToNullable(),
            draft.Status,
            Truncate(draft.Summary, ScheduleRun.MaxSummaryLength),
            draft.Link.Match<string?>(() => null, link => link),
            draft.Email,
            draft.Recipients);

    protected override void Stamp(ScheduleRun entity, IScheduleRunCommands.ScheduleRunDraft draft) =>
        Database.Entry(entity).Property<Guid>(ScheduleRunConfiguration.ScheduleIdProperty).CurrentValue = draft.ScheduleId;

    protected override Task<Option<string>> Validate(
        Guid key,
        IScheduleRunCommands.ScheduleRunDraft draft,
        CancellationToken cancellationToken) =>
        Task.FromResult<Option<string>>(
            draft.ScheduleId == Guid.Empty
            || draft.Recipients < 0
            || draft.Link.Match(() => false, link => link.Length > ScheduleRun.MaxLinkLength)
            || !Enum.IsDefined(draft.Status)
            || !Enum.IsDefined(draft.Email)
                ? Some(InvalidReason)
                : None);

    private static string Truncate(string value, int length) =>
        value.Length <= length ? value : value[..length];
}
