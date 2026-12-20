using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Database;

public sealed class ReportStore(AbstractCoreContext context)
{
    public sealed record Page(long Total, int PageNumber, int PageSize, long PageCount, IReadOnlyList<UserReportDto> Items);

    public async Task<Page> List(
        string? status, int page, int pageSize, bool deleted, CancellationToken cancellationToken)
    {
        using var scope = context.SoftDelete.IncludeDeleted(deleted);
        var state = deleted ? DeletionState.Deleted : DeletionState.Active;
        var rows = context.UserReports.InDeletionState(context, AbstractCoreContext.DeletionRecorded, state)
            .LatestOf(context.UserReports);
        if (status is not null)
        {
            rows = rows.Where(report => report.Status == status);
        }

        var total = await rows.LongCountAsync(cancellationToken);
        var items = await context.OrderByCreation(rows, true).Skip((page - 1) * pageSize).Take(pageSize)
            .Select(report => new UserReportDto(
                new(EF.Property<Guid>(report, VersionedColumns.Key), EF.Property<long>(report, VersionedColumns.Version)),
                EF.Property<Guid>(report, "ReporterId"),
                EF.Property<Guid>(report, "ConversationId"),
                EF.Property<string>(report, "TargetIds"),
                report.Reason,
                EF.Property<string>(report, "SourceType"),
                EF.Property<Guid>(report, "SourceId"),
                EF.Property<Guid?>(report, "SourceAuthorId"),
                report.EvidenceContent,
                report.Status,
                EF.Property<Guid?>(report, "ResolvedById"),
                report.Resolution,
                report.ReporterMessage,
                report.ReportedEmail))
            .ToListAsync(cancellationToken);
        return new Page(total, page, pageSize, (total + pageSize - 1) / pageSize, items);
    }

    public async Task<Option<UserReportDto>> Find(Guid id, bool deleted, CancellationToken cancellationToken)
    {
        using var scope = context.SoftDelete.IncludeDeleted(deleted);
        var state = deleted ? DeletionState.Deleted : DeletionState.Active;
        var item = await context.UserReports.InDeletionState(context, AbstractCoreContext.DeletionRecorded, state)
            .LatestOf(context.UserReports).OfKey(id)
            .Select(report => new UserReportDto(
                new(EF.Property<Guid>(report, VersionedColumns.Key), EF.Property<long>(report, VersionedColumns.Version)),
                EF.Property<Guid>(report, "ReporterId"),
                EF.Property<Guid>(report, "ConversationId"),
                EF.Property<string>(report, "TargetIds"),
                report.Reason,
                EF.Property<string>(report, "SourceType"),
                EF.Property<Guid>(report, "SourceId"),
                EF.Property<Guid?>(report, "SourceAuthorId"),
                report.EvidenceContent,
                report.Status,
                EF.Property<Guid?>(report, "ResolvedById"),
                report.Resolution,
                report.ReporterMessage,
                report.ReportedEmail))
            .SingleOrDefaultAsync(cancellationToken);
        return item is null ? None : Some(item);
    }

    public async Task Save(UserReportDto report, CancellationToken cancellationToken)
    {
        await using var transaction = context.Database.CurrentTransaction is null
            ? await context.Database.BeginTransactionAsync(cancellationToken)
            : null;
        var entity = new UserReport(
            report.Reason, report.SourceType, report.EvidenceContent, report.Status,
            report.Resolution, report.ReporterMessage, report.ReportedEmail);
        var tracked = context.Add(entity);
        tracked.StampVersionedKey(report.Id.Key, report.Id.Version);
        tracked.Property<Guid>("ReporterId").CurrentValue = report.ReporterId;
        tracked.Property<Guid>("ConversationId").CurrentValue = report.ConversationId;
        tracked.Property<string>("TargetIds").CurrentValue = report.TargetIds;
        tracked.Property<Guid>("SourceId").CurrentValue = report.SourceId;
        tracked.Property<Guid?>("SourceAuthorId").CurrentValue = report.SourceAuthorId;
        tracked.Property<Guid?>("ResolvedById").CurrentValue = report.ResolvedById;
        await context.SaveChangesAsync(cancellationToken);
        if (report.Id.Version == 1)
        {
            await new NotificationStore(context).Raise(new ModuleNotification(
                "core", $"report:{report.Id.Key}", "notifications.report", "#/manage/reports",
                None, Some(GrantName.Of(GrantArea.Report, GrantAction.Manage))), cancellationToken);
        }
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
    }

    public async Task<IReadOnlyList<ReportEmailDeliveryDto>> Deliveries(Guid reportId, CancellationToken cancellationToken)
    {
        return await context.ReportEmailDeliveries.LatestOf(context.ReportEmailDeliveries)
            .Where(delivery => EF.Property<Guid>(delivery, ReportEmailDeliveryConfiguration.ReportIdProperty) == reportId)
            .Select(delivery => new ReportEmailDeliveryDto(
                new(EF.Property<Guid>(delivery, VersionedColumns.Key), EF.Property<long>(delivery, VersionedColumns.Version)),
                EF.Property<Guid>(delivery, ReportEmailDeliveryConfiguration.ReportIdProperty),
                EF.Property<Guid>(delivery, ReportEmailDeliveryConfiguration.UserIdProperty),
                delivery.Email, delivery.Body, delivery.Status))
            .ToListAsync(cancellationToken);
    }

    public void StageDelivery(ReportEmailDeliveryDto delivery)
    {
        var entity = new ReportEmailDelivery(delivery.Email, delivery.Body, delivery.Status);
        var tracked = context.Add(entity);
        tracked.StampVersionedKey(delivery.Id.Key, delivery.Id.Version);
        tracked.Property<Guid>(ReportEmailDeliveryConfiguration.ReportIdProperty).CurrentValue = delivery.ReportId;
        tracked.Property<Guid>(ReportEmailDeliveryConfiguration.UserIdProperty).CurrentValue = delivery.UserId;
    }

    public async Task<bool> Delete(Guid id, string action, CancellationToken cancellationToken)
    {
        var rows = context.UserReports.OfKey(id);
        var changed = action switch
        {
            "delete" => await context.MarkSoftDeletedAsync(rows, cancellationToken),
            "restore" => await context.MarkRestoredAsync(rows, cancellationToken),
            "hard/delete" => await context.MarkHardDeletedAsync(rows, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        if (changed == 0)
        {
            return false;
        }

        if (action == "hard/delete")
        {
            using var scope = context.SoftDelete.IncludeDeleted();
            foreach (var delivery in await context.ReportEmailDeliveries
                         .Where(delivery => EF.Property<Guid>(delivery, ReportEmailDeliveryConfiguration.ReportIdProperty) == id)
                         .ToListAsync(cancellationToken))
            {
                context.HardDelete(delivery);
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        return true;
    }
}
