using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.FanSub.Common;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Behind.FanSub.WebApi;

public sealed class FanSubNotificationAccess(IFanSubContext context) : IModuleNotificationAccess
{
    public string ModuleKey => FanSubModuleNames.Key;

    public Task<bool> CanRead(
        HttpContext http, Guid userId, ModuleNotification notification, CancellationToken cancellationToken) =>
        CanReadForUser(userId, notification, cancellationToken);

    public async Task<bool> CanReadForUser(
        Guid userId, ModuleNotification notification, CancellationToken cancellationToken)
    {
        var parts = notification.EventKey.Split(':');
        if (parts.Length != 3
            || !Guid.TryParse(parts[1], out var id)
            || !long.TryParse(parts[2], out var version) || version < 1)
        {
            return false;
        }

        return parts[0] switch
        {
            "registration" => await CanReadRegistration(userId, notification, id, version, cancellationToken),
            "release-submission" => await CanReadReleaseSubmission(userId, notification, id, version, cancellationToken),
            "account-link" => await CanReadAccountLink(userId, notification, id, version, cancellationToken),
            "work-release" => await CanReadWorkRelease(userId, notification, id, cancellationToken),
            _ => false
        };
    }

    private async Task<bool> CanReadAccountLink(
        Guid userId, ModuleNotification notification, Guid id, long version, CancellationToken cancellationToken)
    {
        var links = context.InDeletionState(context.FanSubTeamMemberAccountLinks, DeletionState.Active);
        var current = await links.LatestOf(context.FanSubTeamMemberAccountLinks).OfKey(id)
            .Select(link => new
            {
                Version = EF.Property<long>(link, VersionedColumns.Version),
                TeamId = EF.Property<Guid>(link, "TeamId"),
                link.Status
            }).SingleOrDefaultAsync(cancellationToken);
        if (current is null || current.Version != version
            || !await context.InDeletionState(context.FanSubTeams, DeletionState.Active)
                .LatestOf(context.FanSubTeams).OfKey(current.TeamId).AnyAsync(cancellationToken))
        {
            return false;
        }
        if (current.Status is FanSubTeamMemberAccountLinkStatus.Pending
            or FanSubTeamMemberAccountLinkStatus.RemovalPending)
        {
            return notification.RecipientId.IsNone()
                && notification.RequiredGrant == FunctionalExtensions.Some(FanSubModuleNames.TeamMemberAccountModerationGrant);
        }
        if (version < 2 || notification.RecipientId != FunctionalExtensions.Some(userId)
            || notification.RequiredGrant != FunctionalExtensions.Some(FanSubModuleNames.TeamWriteGrant))
        {
            return false;
        }
        var previous = await links.OfKey(id)
            .Where(link => EF.Property<long>(link, VersionedColumns.Version) == version - 1)
            .Select(link => new
            {
                link.Status,
                link.RequestedBy,
                RemovalRequestedBy = EF.Property<Guid?>(link, "RemovalRequestedBy")
            }).SingleOrDefaultAsync(cancellationToken);
        return previous is not null && (previous.Status == FanSubTeamMemberAccountLinkStatus.Pending
            && previous.RequestedBy == userId
            || previous.Status == FanSubTeamMemberAccountLinkStatus.RemovalPending
            && previous.RemovalRequestedBy == userId);
    }

    private async Task<bool> CanReadWorkRelease(
        Guid userId, ModuleNotification notification, Guid id, CancellationToken cancellationToken) =>
        notification.RecipientId == FunctionalExtensions.Some(userId)
        && notification.RequiredGrant == FunctionalExtensions.Some(FanSubModuleNames.TranslationReadGrant)
        && (await new FanSubCatalogQueries(context).ResolvePublicReleases([id], cancellationToken)).Count != 0;

    private async Task<bool> CanReadRegistration(
        Guid userId, ModuleNotification notification, Guid id, long version, CancellationToken cancellationToken)
    {
        var request = await context.InDeletionState(context.FanSubTeamRegistrationRequests, DeletionState.Active)
            .LatestOf(context.FanSubTeamRegistrationRequests).OfKey(id)
            .Select(item => new
            {
                Version = EF.Property<long>(item, VersionedColumns.Version),
                TeamId = EF.Property<Guid>(item, "TeamId"),
                item.SubmittedBy,
                item.Status
            }).SingleOrDefaultAsync(cancellationToken);
        if (request is null || request.Version != version)
        {
            return false;
        }

        if (!await context.InDeletionState(context.FanSubTeams, DeletionState.Active)
                .LatestOf(context.FanSubTeams).OfKey(request.TeamId).AnyAsync(cancellationToken))
        {
            return false;
        }

        return request.Status == FanSubTeamRegistrationStatus.Pending
            ? notification.RequiredGrant == FunctionalExtensions.Some(FanSubModuleNames.TeamRegistrationModerationGrant)
              && notification.RecipientId.IsNone()
            : notification.RecipientId == FunctionalExtensions.Some(userId)
              && request.SubmittedBy == userId;
    }

    private async Task<bool> CanReadReleaseSubmission(
        Guid userId, ModuleNotification notification, Guid id, long version, CancellationToken cancellationToken)
    {
        var submissions = context.InDeletionState(context.FanSubReleaseSubmissions, DeletionState.Active)
            .LatestOf(context.FanSubReleaseSubmissions).OfKey(id);
        var releases = context.InDeletionState(context.Releases, DeletionState.Active).LatestOf(context.Releases);
        var units = context.InDeletionState(context.WorkUnits, DeletionState.Active).LatestOf(context.WorkUnits);
        var works = context.InDeletionState(context.Works, DeletionState.Active).LatestOf(context.Works);
        var properties = context.InDeletionState(context.IntellectualProperties, DeletionState.Active)
            .LatestOf(context.IntellectualProperties);
        var teams = context.InDeletionState(context.FanSubTeams, DeletionState.Active).LatestOf(context.FanSubTeams);
        var request = await submissions
            .Join(releases, submission => EF.Property<Guid>(submission, "ReleaseId"),
                release => EF.Property<Guid>(release, VersionedColumns.Key),
                (submission, release) => new { submission, release })
            .Join(units, row => EF.Property<Guid>(row.release, "WorkUnitId"),
                unit => EF.Property<Guid>(unit, VersionedColumns.Key),
                (row, unit) => new { row.submission, unit })
            .Join(works, row => EF.Property<Guid>(row.unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (row, work) => new { row.submission, work })
            .Join(properties, row => EF.Property<Guid>(row.work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (row, _) => row.submission)
            .Join(teams, submission => EF.Property<Guid>(submission, "SubmitterTeamId"),
                team => EF.Property<Guid>(team, VersionedColumns.Key),
                (submission, _) => new
                {
                    Version = EF.Property<long>(submission, VersionedColumns.Version),
                    submission.SubmittedBy,
                    submission.Status
                })
            .SingleOrDefaultAsync(cancellationToken);
        if (request is null || request.Version != version)
        {
            return false;
        }

        return request.Status == FanSubReleaseSubmissionStatus.Pending
            ? notification.RequiredGrant == FunctionalExtensions.Some(FanSubModuleNames.ReleaseSubmissionModerationGrant)
              && notification.RecipientId.IsNone()
            : notification.RequiredGrant == FunctionalExtensions.Some(FanSubModuleNames.TranslationWriteGrant)
              && notification.RecipientId == FunctionalExtensions.Some(userId)
              && request.SubmittedBy == userId;
    }
}
