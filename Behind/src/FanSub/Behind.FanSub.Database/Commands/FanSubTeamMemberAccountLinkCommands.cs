using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.FanSub.Common;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Commands;

public sealed class FanSubTeamMemberAccountLinkCommands(
    IFanSubContext context,
    TimeProvider timeProvider,
    IModuleNotifications notifications)
    : FanSubCommands<FanSubTeamMemberAccountLink, FanSubTeamMemberAccountLinkDraft>(context),
        IFanSubTeamMemberAccountLinkCommands
{
    public async Task<VersionedSaveResult> AssignDirect(
        Guid teamId,
        long teamVersion,
        int memberIndex,
        Guid accountId,
        Guid managerId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var currentTeamVersion = await CurrentActiveTeamVersion(teamId, cancellationToken);
        if (currentTeamVersion is null)
        {
            return new VersionedSaveResult.NotFound();
        }

        if (currentTeamVersion.Value != teamVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }

        var now = timeProvider.GetUtcNow();
        var pendingLink = await ActiveLatest(FanSub.FanSubTeamMemberAccountLinks)
            .Where(link => EF.Property<Guid>(link, "TeamId") == teamId
                           && EF.Property<long>(link, "TeamVersion") == teamVersion
                           && EF.Property<int>(link, "MemberIndex") == memberIndex
                           && EF.Property<Guid>(link, "AccountId") == accountId
                           && link.Status == FanSubTeamMemberAccountLinkStatus.Pending)
            .Select(link => new
            {
                Id = EF.Property<Guid>(link, VersionedColumns.Key),
                Version = EF.Property<long>(link, VersionedColumns.Version),
                link.RequestedBy
            })
            .SingleOrDefaultAsync(cancellationToken);
        var draft = new FanSubTeamMemberAccountLinkDraft(
                teamId,
                teamVersion,
                memberIndex,
                accountId,
                pendingLink?.RequestedBy ?? managerId,
                FanSubTeamMemberAccountLinkStatus.Approved,
                Some(managerId),
                Some(now),
                Some(pendingLink is null
                    ? "Assigned directly by a team manager."
                    : "Approved directly by a team manager."),
                None,
                None);
        var result = pendingLink is null
            ? await base.Create(draft, cancellationToken)
            : await base.Update(pendingLink.Id, pendingLink.Version, draft, cancellationToken);
        if (result is VersionedSaveResult.Saved)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    public async Task<VersionedSaveResult> RemoveDirect(
        Guid teamId,
        long teamVersion,
        Guid linkId,
        long expectedVersion,
        Guid managerId,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var current = await ActiveLatest(FanSub.FanSubTeamMemberAccountLinks)
            .OfKey(linkId)
            .Select(link => new
            {
                Version = EF.Property<long>(link, VersionedColumns.Version),
                TeamId = EF.Property<Guid>(link, "TeamId"),
                TeamVersion = EF.Property<long>(link, "TeamVersion"),
                MemberIndex = EF.Property<int>(link, "MemberIndex"),
                AccountId = EF.Property<Guid>(link, "AccountId"),
                link.RequestedBy,
                link.Status,
                RemovalRequestedBy = EF.Property<Guid?>(link, "RemovalRequestedBy").ToOption(),
                RemovalRequestedAt = EF.Property<DateTimeOffset?>(link, "RemovalRequestedAt").ToOption()
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (current is null || current.TeamId != teamId)
        {
            return new VersionedSaveResult.NotFound();
        }

        if (current.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }

        var currentTeamVersion = await CurrentActiveTeamVersion(teamId, cancellationToken);
        if (currentTeamVersion is null)
        {
            return new VersionedSaveResult.NotFound();
        }

        if (currentTeamVersion.Value != teamVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }

        if (managerId == Guid.Empty
            || current.Status is not (FanSubTeamMemberAccountLinkStatus.Pending
                or FanSubTeamMemberAccountLinkStatus.Approved
                or FanSubTeamMemberAccountLinkStatus.RemovalPending))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.TeamMemberAccountLinkAlreadyReviewed);
        }

        var assignments = await ActiveLatest(FanSub.FanSubTeamMemberAccountLinks)
            .Where(link => EF.Property<Guid>(link, "TeamId") == teamId
                           && EF.Property<Guid>(link, "AccountId") == current.AccountId
                           && (link.Status == FanSubTeamMemberAccountLinkStatus.Pending
                               || link.Status == FanSubTeamMemberAccountLinkStatus.Approved
                               || link.Status == FanSubTeamMemberAccountLinkStatus.RemovalPending))
            .Select(link => new
            {
                Id = EF.Property<Guid>(link, VersionedColumns.Key),
                Version = EF.Property<long>(link, VersionedColumns.Version),
                TeamVersion = EF.Property<long>(link, "TeamVersion"),
                MemberIndex = EF.Property<int>(link, "MemberIndex"),
                AccountId = EF.Property<Guid>(link, "AccountId"),
                link.RequestedBy,
                link.Status,
                RemovalRequestedBy = EF.Property<Guid?>(link, "RemovalRequestedBy").ToOption(),
                RemovalRequestedAt = EF.Property<DateTimeOffset?>(link, "RemovalRequestedAt").ToOption()
            })
            .ToListAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        VersionedSaveResult? primaryResult = null;
        foreach (var assignment in assignments)
        {
            var result = await base.Update(
                assignment.Id,
                assignment.Version,
                new FanSubTeamMemberAccountLinkDraft(
                    teamId,
                    assignment.TeamVersion,
                    assignment.MemberIndex,
                    assignment.AccountId,
                    assignment.RequestedBy,
                    FanSubTeamMemberAccountLinkStatus.Removed,
                    Some(managerId),
                    Some(now),
                    Some("Removed directly by a team manager."),
                    assignment.RemovalRequestedBy,
                    assignment.RemovalRequestedAt),
                cancellationToken);
            if (result is not VersionedSaveResult.Saved)
            {
                return result;
            }

            if (assignment.Id == linkId)
            {
                primaryResult = result;
            }
        }

        if (primaryResult is null)
        {
            return new VersionedSaveResult.NotFound();
        }

        await transaction.CommitAsync(cancellationToken);
        return primaryResult;
    }

    public Task<VersionedSaveResult> RequestLink(
        Guid teamId,
        long teamVersion,
        int memberIndex,
        Guid accountId,
        Guid requestedBy,
        CancellationToken cancellationToken = default) =>
        CreateWithinSerializableTransaction(
            new FanSubTeamMemberAccountLinkDraft(
                teamId,
                teamVersion,
                memberIndex,
                accountId,
                requestedBy,
                FanSubTeamMemberAccountLinkStatus.Pending,
                None,
                None,
                None,
                None,
                None),
            cancellationToken);

    public async Task<VersionedSaveResult> RequestRemoval(
        Guid linkId,
        long expectedVersion,
        Guid requestedBy,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var current = await ActiveLatest(FanSub.FanSubTeamMemberAccountLinks)
            .OfKey(linkId)
            .Select(link => new
            {
                Version = EF.Property<long>(link, VersionedColumns.Version),
                TeamId = EF.Property<Guid>(link, "TeamId"),
                TeamVersion = EF.Property<long>(link, "TeamVersion"),
                MemberIndex = EF.Property<int>(link, "MemberIndex"),
                AccountId = EF.Property<Guid>(link, "AccountId"),
                link.RequestedBy,
                link.Status
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (current is null)
        {
            return new VersionedSaveResult.NotFound();
        }

        if (current.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }

        if (current.Status != FanSubTeamMemberAccountLinkStatus.Approved || requestedBy == Guid.Empty)
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidTeamMemberAccountLink);
        }

        var result = await base.Update(
            linkId,
            expectedVersion,
            new FanSubTeamMemberAccountLinkDraft(
                current.TeamId,
                current.TeamVersion,
                current.MemberIndex,
                current.AccountId,
                current.RequestedBy,
                FanSubTeamMemberAccountLinkStatus.RemovalPending,
                None,
                None,
                None,
                Some(requestedBy),
                Some(timeProvider.GetUtcNow())),
            cancellationToken);
        if (result is VersionedSaveResult.Saved)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    public async Task<VersionedSaveResult> Review(
        Guid linkId,
        long expectedVersion,
        Guid reviewerId,
        FanSubTeamMemberAccountLinkDecision decision,
        Option<string> note,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await DatabaseTransactions.BeginSerializable(FanSub, cancellationToken);
        var current = await ActiveLatest(FanSub.FanSubTeamMemberAccountLinks)
            .OfKey(linkId)
            .Select(link => new
            {
                Version = EF.Property<long>(link, VersionedColumns.Version),
                TeamId = EF.Property<Guid>(link, "TeamId"),
                TeamVersion = EF.Property<long>(link, "TeamVersion"),
                MemberIndex = EF.Property<int>(link, "MemberIndex"),
                AccountId = EF.Property<Guid>(link, "AccountId"),
                RemovalRequestedBy = EF.Property<Guid?>(link, "RemovalRequestedBy").ToOption(),
                RemovalRequestedAt = EF.Property<DateTimeOffset?>(link, "RemovalRequestedAt").ToOption(),
                link.RequestedBy,
                link.Status
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (current is null)
        {
            return new VersionedSaveResult.NotFound();
        }

        if (current.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict();
        }

        if (reviewerId == Guid.Empty
            || decision is not (FanSubTeamMemberAccountLinkDecision.Approve
                or FanSubTeamMemberAccountLinkDecision.Reject))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidTeamMemberAccountLinkDecision);
        }

        var status = (current.Status, decision) switch
        {
            (FanSubTeamMemberAccountLinkStatus.Pending, FanSubTeamMemberAccountLinkDecision.Approve) =>
                FanSubTeamMemberAccountLinkStatus.Approved,
            (FanSubTeamMemberAccountLinkStatus.Pending, FanSubTeamMemberAccountLinkDecision.Reject) =>
                FanSubTeamMemberAccountLinkStatus.Rejected,
            (FanSubTeamMemberAccountLinkStatus.RemovalPending, FanSubTeamMemberAccountLinkDecision.Approve) =>
                FanSubTeamMemberAccountLinkStatus.Removed,
            (FanSubTeamMemberAccountLinkStatus.RemovalPending, FanSubTeamMemberAccountLinkDecision.Reject) =>
                FanSubTeamMemberAccountLinkStatus.Approved,
            _ => FanSubTeamMemberAccountLinkStatus.Pending
        };
        if (current.Status is not (FanSubTeamMemberAccountLinkStatus.Pending
            or FanSubTeamMemberAccountLinkStatus.RemovalPending))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.TeamMemberAccountLinkAlreadyReviewed);
        }

        var normalizedNote = note.Match(
            () => None,
            value => string.IsNullOrWhiteSpace(value) ? None : Some(value.Trim()));
        if (normalizedNote.Match(
                () => false,
                value => value.Length > FanSubTeamMemberAccountLink.MaxDecisionNoteLength))
        {
            return new VersionedSaveResult.Rejected(FanSubRejections.InvalidTeamMemberAccountLinkDecision);
        }

        var result = await base.Update(
            linkId,
            expectedVersion,
            new FanSubTeamMemberAccountLinkDraft(
                current.TeamId,
                current.TeamVersion,
                current.MemberIndex,
                current.AccountId,
                current.RequestedBy,
                status,
                Some(reviewerId),
                Some(timeProvider.GetUtcNow()),
                normalizedNote,
                current.RemovalRequestedBy,
                current.RemovalRequestedAt),
            cancellationToken);
        if (result is VersionedSaveResult.Saved)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    private Task<long?> CurrentActiveTeamVersion(Guid teamId, CancellationToken cancellationToken) =>
        ActiveLatest(FanSub.FanSubTeams)
            .Where(team => EF.Property<Guid>(team, VersionedColumns.Key) == teamId)
            .Select(team => (long?)EF.Property<long>(team, VersionedColumns.Version))
            .SingleOrDefaultAsync(cancellationToken);

    protected override FanSubTeamMemberAccountLink Build(FanSubTeamMemberAccountLinkDraft draft) =>
        new(draft.RequestedBy, draft.Status);

    protected override async Task Saved(
        VersionedKey<Guid> id, FanSubTeamMemberAccountLinkDraft draft, CancellationToken cancellationToken)
    {
        var pending = draft.Status is FanSubTeamMemberAccountLinkStatus.Pending
            or FanSubTeamMemberAccountLinkStatus.RemovalPending;
        var previous = id.Version > 1
            ? await FanSub.FanSubTeamMemberAccountLinks.OfKey(id.Key)
                .Where(link => EF.Property<long>(link, VersionedColumns.Version) == id.Version - 1)
                .Select(link => new
                {
                    link.Status,
                    link.RequestedBy,
                    RemovalRequestedBy = EF.Property<Guid?>(link, "RemovalRequestedBy")
                }).SingleOrDefaultAsync(cancellationToken)
            : null;
        if (!pending && previous?.Status is not (FanSubTeamMemberAccountLinkStatus.Pending
                or FanSubTeamMemberAccountLinkStatus.RemovalPending))
        {
            return;
        }

        var removal = pending
            ? draft.Status == FanSubTeamMemberAccountLinkStatus.RemovalPending
            : previous!.Status == FanSubTeamMemberAccountLinkStatus.RemovalPending;
        var title = pending
            ? removal ? "fansub.notifications.accountRemovalPending" : "fansub.notifications.accountLinkPending"
            : removal
                ? draft.Status == FanSubTeamMemberAccountLinkStatus.Removed
                    ? "fansub.notifications.accountRemovalApproved" : "fansub.notifications.accountRemovalRejected"
                : draft.Status == FanSubTeamMemberAccountLinkStatus.Approved
                    ? "fansub.notifications.accountLinkApproved" : "fansub.notifications.accountLinkRejected";
        var recipient = pending ? None : removal
            ? previous!.RemovalRequestedBy.ToOption() : Some(previous!.RequestedBy);
        if (!pending && recipient.IsNone())
        {
            throw new InvalidOperationException("The account-link request has no requester.");
        }

        await notifications.Raise(new ModuleNotification(
            FanSubModuleNames.Key, $"account-link:{id.Key}:{id.Version}", title,
            pending ? "#/manage/fansub/team-member-account-links" : "#/manage/fansub/teams",
            recipient, Some(pending ? FanSubModuleNames.TeamMemberAccountModerationGrant
                : FanSubModuleNames.TeamWriteGrant)), cancellationToken);
    }

    protected override void Stamp(
        FanSubTeamMemberAccountLink entity,
        FanSubTeamMemberAccountLinkDraft draft)
    {
        Database.Entry(entity).Property<Guid>("TeamId").CurrentValue = draft.TeamId;
        Database.Entry(entity).Property<long>("TeamVersion").CurrentValue = draft.TeamVersion;
        Database.Entry(entity).Property<int>("MemberIndex").CurrentValue = draft.MemberIndex;
        Database.Entry(entity).Property<Guid>("AccountId").CurrentValue = draft.AccountId;
        Database.Entry(entity).Property<Guid?>("ReviewedBy").CurrentValue = draft.ReviewedBy.ToNullable();
        Database.Entry(entity).Property<DateTimeOffset?>("ReviewedAt").CurrentValue = draft.ReviewedAt.ToNullable();
        Database.Entry(entity).Property<string?>("DecisionNote").CurrentValue = draft.DecisionNote.ToNullable();
        Database.Entry(entity).Property<Guid?>("RemovalRequestedBy").CurrentValue =
            draft.RemovalRequestedBy.ToNullable();
        Database.Entry(entity).Property<DateTimeOffset?>("RemovalRequestedAt").CurrentValue =
            draft.RemovalRequestedAt.ToNullable();
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        FanSubTeamMemberAccountLinkDraft draft,
        CancellationToken cancellationToken)
    {
        if (draft.TeamId == Guid.Empty
            || draft.TeamVersion < 1
            || draft.MemberIndex < 0
            || draft.AccountId == Guid.Empty
            || draft.RequestedBy == Guid.Empty
            || !Enum.IsDefined(draft.Status)
            || (draft.Status is FanSubTeamMemberAccountLinkStatus.Pending
                or FanSubTeamMemberAccountLinkStatus.RemovalPending)
                && (!draft.ReviewedBy.IsNone() || !draft.ReviewedAt.IsNone() || !draft.DecisionNote.IsNone())
            || (draft.Status is FanSubTeamMemberAccountLinkStatus.Approved
                or FanSubTeamMemberAccountLinkStatus.Rejected
                or FanSubTeamMemberAccountLinkStatus.Removed)
                && (draft.ReviewedBy.Match(() => true, reviewerId => reviewerId == Guid.Empty)
                    || draft.ReviewedAt.IsNone()
                    || draft.DecisionNote.Match(
                        () => false,
                        value => value.Length > FanSubTeamMemberAccountLink.MaxDecisionNoteLength))
            || (draft.Status == FanSubTeamMemberAccountLinkStatus.RemovalPending
                && (draft.RemovalRequestedBy.Match(() => true, accountId => accountId == Guid.Empty)
                    || draft.RemovalRequestedAt.IsNone()))
            || (draft.Status == FanSubTeamMemberAccountLinkStatus.Pending
                && (!draft.RemovalRequestedBy.IsNone() || !draft.RemovalRequestedAt.IsNone()))
            || (draft.RemovalRequestedBy.IsNone() != draft.RemovalRequestedAt.IsNone()))
        {
            return Some(FanSubRejections.InvalidTeamMemberAccountLink);
        }

        using var deletedProfiles = FanSub.SoftDelete.IncludeDeleted();
        var teamProfile = await FanSub.FanSubTeams
            .Where(team => EF.Property<Guid>(team, VersionedColumns.Key) == draft.TeamId
                           && EF.Property<long>(team, VersionedColumns.Version) == draft.TeamVersion)
            .Select(team => new { team.Members, team.MemberStatuses })
            .SingleOrDefaultAsync(cancellationToken);
        if (teamProfile is null || teamProfile.Members.Length <= draft.MemberIndex)
        {
            return Some(FanSubRejections.UnknownTeamMember);
        }
        if (teamProfile.MemberStatuses is not null
            && draft.MemberIndex < teamProfile.MemberStatuses.Value.Length
            && teamProfile.MemberStatuses.Value[draft.MemberIndex] != FanSubTeamMemberStatus.Active)
        {
            return Some(FanSubRejections.InvalidTeamMemberAccountLink);
        }

        var duplicate = await ActiveLatest(FanSub.FanSubTeamMemberAccountLinks)
            .AnyAsync(
                link => EF.Property<Guid>(link, "TeamId") == draft.TeamId
                        && EF.Property<long>(link, "TeamVersion") == draft.TeamVersion
                        && (EF.Property<int>(link, "MemberIndex") == draft.MemberIndex
                            || EF.Property<Guid>(link, "AccountId") == draft.AccountId)
                        && EF.Property<Guid>(link, VersionedColumns.Key) != key
                        && (link.Status == FanSubTeamMemberAccountLinkStatus.Pending
                            || link.Status == FanSubTeamMemberAccountLinkStatus.Approved
                            || link.Status == FanSubTeamMemberAccountLinkStatus.RemovalPending),
                cancellationToken);
        return Reject(duplicate, FanSubRejections.DuplicateTeamMemberAccountLink);
    }
}
