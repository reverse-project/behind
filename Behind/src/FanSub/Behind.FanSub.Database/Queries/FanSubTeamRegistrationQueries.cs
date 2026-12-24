using System.Collections.Immutable;
using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubTeamRegistrationQueries(IFanSubContext context)
    : IFanSubTeamRegistrationQueries
{
    public async Task<Option<FanSubTeamRegistrationListing>> Find(
        Guid requestId,
        CancellationToken cancellationToken = default)
    {
        using var scope = context.SoftDelete.IncludeDeleted();
        var row = await Requests()
            .OfKey(requestId)
            .Join(
                Profiles(),
                request => new
                {
                    TeamId = EF.Property<Guid>(request, "TeamId"),
                    TeamVersion = EF.Property<long>(request, "TeamVersion")
                },
                team => new
                {
                    TeamId = EF.Property<Guid>(team, VersionedColumns.Key),
                    TeamVersion = EF.Property<long>(team, VersionedColumns.Version)
                },
                (request, team) => new RegistrationRow(
                    EF.Property<Guid>(request, VersionedColumns.Key),
                    EF.Property<long>(request, VersionedColumns.Version),
                    EF.Property<Guid>(request, "TeamId"),
                    EF.Property<long>(request, "TeamVersion"),
                    team.FullName,
                    team.ShortCode,
                    team.Members,
                    team.MemberStatuses,
                    EF.Property<string?>(team, "WebsiteUrl").ToOption(),
                    team.Description,
                    EF.Property<Guid?>(team, "LogoId").ToOption(),
                    request.SubmittedBy,
                    request.Status,
                    EF.Property<Guid?>(request, "ReviewedBy").ToOption(),
                    EF.Property<DateTimeOffset?>(request, "ReviewedAt").ToOption(),
                    EF.Property<string?>(request, "DecisionNote").ToOption()))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

        return row is null ? None : Some(ToListing(row));
    }

    public async Task<PagedResult<FanSubTeamRegistrationListing>> List(
        ListRequest request,
        Option<FanSubTeamRegistrationStatus> status = default,
        CancellationToken cancellationToken = default)
    {
        using var scope = context.SoftDelete.IncludeDeleted();
        var page = request.Flipper;
        var requests = Requests();
        requests = status.Match(
            () => requests,
            requestedStatus => requests.Where(request => request.Status == requestedStatus));

        var matching = requests.Join(
            Profiles(),
            request => new
            {
                TeamId = EF.Property<Guid>(request, "TeamId"),
                TeamVersion = EF.Property<long>(request, "TeamVersion")
            },
            team => new
            {
                TeamId = EF.Property<Guid>(team, VersionedColumns.Key),
                TeamVersion = EF.Property<long>(team, VersionedColumns.Version)
            },
            (request, team) => new { Request = request, Team = team });

        matching = request.Search.Map(value => value.Trim().ToLowerInvariant()).Match(
            () => matching,
            value => string.IsNullOrEmpty(value)
                ? matching
                : matching.Where(row => row.Team.FullName.ToLower().Contains(value)
                                        || row.Team.ShortCode.ToLower().Contains(value)));
        var total = await matching.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                matching.OrderBy(row => row.Request.Status)
                    .ThenBy(row => row.Team.ShortCode.ToLower())
                    .ThenBy(row => EF.Property<Guid>(row.Request, VersionedColumns.Key))
                    .Select(row => new RegistrationRow(
                        EF.Property<Guid>(row.Request, VersionedColumns.Key),
                        EF.Property<long>(row.Request, VersionedColumns.Version),
                        EF.Property<Guid>(row.Request, "TeamId"),
                        EF.Property<long>(row.Request, "TeamVersion"),
                        row.Team.FullName,
                        row.Team.ShortCode,
                        row.Team.Members,
                        row.Team.MemberStatuses,
                        EF.Property<string?>(row.Team, "WebsiteUrl").ToOption(),
                        row.Team.Description,
                        EF.Property<Guid?>(row.Team, "LogoId").ToOption(),
                        row.Request.SubmittedBy,
                        row.Request.Status,
                        EF.Property<Guid?>(row.Request, "ReviewedBy").ToOption(),
                        EF.Property<DateTimeOffset?>(row.Request, "ReviewedAt").ToOption(),
                        EF.Property<string?>(row.Request, "DecisionNote").ToOption())))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        return page.ToPage(total, results.Select(ToListing).ToList());
    }

    private static FanSubTeamRegistrationListing ToListing(RegistrationRow row) =>
        new(
            row.Id,
            row.Version,
            row.TeamId,
            row.TeamVersion,
            row.TeamFullName,
            row.TeamShortCode,
            row.TeamMembers,
            row.TeamMemberStatuses,
            row.TeamWebsiteUrl,
            row.TeamDescription,
            row.TeamLogoId,
            row.SubmittedBy,
            row.Status,
            row.ReviewedBy,
            row.ReviewedAt,
            row.DecisionNote);

    private IQueryable<FanSubTeamRegistrationRequest> Requests() =>
        context.FanSubTeamRegistrationRequests.LatestOf(context.FanSubTeamRegistrationRequests);

    private IQueryable<FanSubTeam> Profiles() =>
        context.FanSubTeams;

    private sealed record RegistrationRow(
        Guid Id,
        long Version,
        Guid TeamId,
        long TeamVersion,
        string TeamFullName,
        string TeamShortCode,
        ImmutableArray<string> TeamMembers,
        ImmutableArray<FanSubTeamMemberStatus>? TeamMemberStatuses,
        Option<string> TeamWebsiteUrl,
        string TeamDescription,
        Option<Guid> TeamLogoId,
        Guid SubmittedBy,
        FanSubTeamRegistrationStatus Status,
        Option<Guid> ReviewedBy,
        Option<DateTimeOffset> ReviewedAt,
        Option<string> DecisionNote);

}
