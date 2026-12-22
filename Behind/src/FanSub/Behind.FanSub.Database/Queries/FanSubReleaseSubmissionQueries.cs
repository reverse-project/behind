using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubReleaseSubmissionQueries(IFanSubContext context)
    : IFanSubReleaseSubmissionQueries
{
    public Task<bool> IsSubmitted(
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken = default) =>
        context.InDeletionState(context.FanSubReleaseSubmissions, DeletionState.Active)
            .LatestOf(context.FanSubReleaseSubmissions)
            .AnyAsync(submission => EF.Property<Guid>(submission, "ReleaseId") == releaseId
                                    && EF.Property<long>(submission, "ReleaseVersion") == releaseVersion,
                cancellationToken);

    public async Task<Option<FanSubReleaseSubmissionListing>> Find(
        Guid submissionId,
        CancellationToken cancellationToken = default)
    {
        using var scope = context.SoftDelete.IncludeDeleted();
        var row = await Matching(Some(submissionId))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

        return row is null ? None : Some(ToListing(row));
    }

    public async Task<PagedResult<FanSubReleaseSubmissionListing>> List(
        ListRequest request,
        Option<FanSubReleaseSubmissionStatus> status = default,
        CancellationToken cancellationToken = default,
        Option<string> locale = default)
    {
        using var scope = context.SoftDelete.IncludeDeleted();
        var page = request.Flipper;
        var matching = Matching(status: status, search: request.Search, locale: locale);
        var total = await matching.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                matching)
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return page.ToPage(total, results.Select(ToListing).ToList());
    }

    private IQueryable<SubmissionRow> Matching(
        Option<Guid> submissionId = default,
        Option<FanSubReleaseSubmissionStatus> status = default,
        Option<string> search = default,
        Option<string> locale = default)
    {
        var submissions = context.FanSubReleaseSubmissions.LatestOf(context.FanSubReleaseSubmissions);
        submissions = submissionId.Match(
            () => submissions,
            id => submissions.Where(submission => EF.Property<Guid>(submission, VersionedColumns.Key) == id));
        submissions = status.Match(
            () => submissions,
            requestedStatus => submissions.Where(submission => submission.Status == requestedStatus));

        var exactRelease = submissions.Join(
            context.Releases,
            submission => new
            {
                ReleaseId = EF.Property<Guid>(submission, "ReleaseId"),
                ReleaseVersion = EF.Property<long>(submission, "ReleaseVersion")
            },
            release => new
            {
                ReleaseId = EF.Property<Guid>(release, VersionedColumns.Key),
                ReleaseVersion = EF.Property<long>(release, VersionedColumns.Version)
            },
            (submission, release) => new { Submission = submission, Release = release });

        var withTeam = exactRelease
            .Join(
                context.ReleaseTeamMemberships.LatestOf(context.ReleaseTeamMemberships),
                row => new
                {
                    ReleaseId = EF.Property<Guid>(row.Submission, "ReleaseId"),
                    ReleaseVersion = EF.Property<long>(row.Submission, "ReleaseVersion"),
                    TeamId = EF.Property<Guid>(row.Submission, "SubmitterTeamId")
                },
                membership => new
                {
                    ReleaseId = EF.Property<Guid>(membership, "ReleaseId"),
                    ReleaseVersion = EF.Property<long>(membership, "ReleaseVersion"),
                    TeamId = EF.Property<Guid>(membership, "TeamId")
                },
                (row, membership) => new { row.Submission, row.Release, Membership = membership })
            .Join(
                context.FanSubTeams,
                row => new
                {
                    TeamId = EF.Property<Guid>(row.Membership, "TeamId"),
                    TeamVersion = EF.Property<long>(row.Membership, "TeamVersion")
                },
                team => new
                {
                    TeamId = EF.Property<Guid>(team, VersionedColumns.Key),
                    TeamVersion = EF.Property<long>(team, VersionedColumns.Version)
                },
                (row, team) => new { row.Submission, row.Release, row.Membership, Team = team });

        var withOwnerChain = withTeam
            .Join(
                context.WorkUnits.LatestOf(context.WorkUnits),
                row => EF.Property<Guid>(row.Release, "WorkUnitId"),
                unit => EF.Property<Guid>(unit, VersionedColumns.Key),
                (row, unit) => new { row.Submission, row.Release, row.Membership, row.Team, Unit = unit })
            .Join(
                context.Works.LatestOf(context.Works),
                row => EF.Property<Guid>(row.Unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (row, work) => new { row.Submission, row.Release, row.Membership, row.Team, row.Unit, Work = work });

        withOwnerChain = search.Map(value => value.Trim().ToLowerInvariant()).Match(
            () => withOwnerChain,
            value => string.IsNullOrEmpty(value) ? withOwnerChain : withOwnerChain.Where(row =>
                row.Work.Name.ToLower().Contains(value)
                || row.Unit.Name.ToLower().Contains(value)
                || row.Team.FullName.ToLower().Contains(value)
                || row.Team.ShortCode.ToLower().Contains(value)
                || row.Release.Locale.ToLower().Contains(value)
                || row.Release.Description.ToLower().Contains(value)));
        withOwnerChain = locale.Map(value => value.Trim().ToLowerInvariant()).Match(
            () => withOwnerChain,
            value => string.IsNullOrEmpty(value)
                ? withOwnerChain : withOwnerChain.Where(row => row.Release.Locale.ToLower() == value));

        var ordered = withOwnerChain
            .Join(
                context.Releases.LatestOf(context.Releases),
                row => EF.Property<Guid>(row.Submission, "ReleaseId"),
                current => EF.Property<Guid>(current, VersionedColumns.Key),
                (row, current) => new { row, current })
            .OrderBy(pair => pair.row.Submission.Status)
            .ThenBy(pair => pair.row.Release.Locale.ToLower())
            .ThenBy(pair => pair.row.Team.ShortCode.ToLower())
            .ThenBy(pair => EF.Property<Guid>(pair.row.Submission, VersionedColumns.Key));

        return ordered.Select(pair => new SubmissionRow(
            EF.Property<Guid>(pair.row.Submission, VersionedColumns.Key),
            EF.Property<long>(pair.row.Submission, VersionedColumns.Version),
            EF.Property<Guid>(pair.row.Submission, "ReleaseId"),
            EF.Property<long>(pair.row.Submission, "ReleaseVersion"),
            EF.Property<Guid>(pair.row.Unit, VersionedColumns.Key),
            pair.row.Unit.Name,
            EF.Property<Guid>(pair.row.Work, VersionedColumns.Key),
            pair.row.Work.Name,
            pair.row.Release.Locale,
            pair.row.Release.Status,
            pair.row.Release.Description,
            EF.Property<Guid>(pair.row.Membership, "TeamId"),
            EF.Property<long>(pair.row.Membership, "TeamVersion"),
            pair.row.Team.FullName,
            pair.row.Team.ShortCode,
            pair.row.Submission.SubmittedBy,
            pair.row.Submission.Status,
            EF.Property<Guid?>(pair.row.Submission, "ReviewedBy").ToOption(),
            EF.Property<DateTimeOffset?>(pair.row.Submission, "ReviewedAt").ToOption(),
            EF.Property<string?>(pair.row.Submission, "DecisionNote").ToOption(),
            EF.Property<long>(pair.current, VersionedColumns.Version)
                == EF.Property<long>(pair.row.Submission, "ReleaseVersion")
            && pair.current.Status == ReleaseStatus.Draft));
    }

    private static FanSubReleaseSubmissionListing ToListing(SubmissionRow row) =>
        new(
            row.Id,
            row.Version,
            row.ReleaseId,
            row.ReleaseVersion,
            row.WorkUnitId,
            row.WorkUnitName,
            row.WorkId,
            row.WorkName,
            row.Locale,
            row.ReleaseStatus,
            row.ReleaseDescription,
            row.SubmitterTeamId,
            row.SubmitterTeamVersion,
            row.SubmitterTeamFullName,
            row.SubmitterTeamShortCode,
            row.SubmittedBy,
            row.Status,
            row.ReviewedBy,
            row.ReviewedAt,
            row.DecisionNote,
            row.IsCurrentDraft);

    private sealed record SubmissionRow(
        Guid Id,
        long Version,
        Guid ReleaseId,
        long ReleaseVersion,
        Guid WorkUnitId,
        string WorkUnitName,
        Guid WorkId,
        string WorkName,
        string Locale,
        ReleaseStatus ReleaseStatus,
        string ReleaseDescription,
        Guid SubmitterTeamId,
        long SubmitterTeamVersion,
        string SubmitterTeamFullName,
        string SubmitterTeamShortCode,
        Guid SubmittedBy,
        FanSubReleaseSubmissionStatus Status,
        Option<Guid> ReviewedBy,
        Option<DateTimeOffset> ReviewedAt,
        Option<string> DecisionNote,
        bool IsCurrentDraft);

}
