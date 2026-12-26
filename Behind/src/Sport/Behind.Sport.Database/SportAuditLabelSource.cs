using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Sport.Database;

public sealed class SportAuditLabelSource(ISportContext context) : IAuditLabelSource
{
    private const string Separator = " - ";

    public async Task<IReadOnlyList<AuditLabel>> LabelsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default)
    {
        var lookups = new SportLookups(context);

        var disciplines = await lookups.Disciplines(ids, cancellationToken);
        var positions = await lookups.Positions(ids, cancellationToken);
        var statTypes = await lookups.StatTypes(ids, cancellationToken);
        var seasons = await lookups.Seasons(ids, cancellationToken);
        var teams = await lookups.Teams(ids, cancellationToken);
        var players = await lookups.Players(ids, cancellationToken);
        using var scope = context.SoftDelete.IncludeDeleted();
        var membershipRows = await context.PlayerSeasons.OfKeys(ids).LatestOf(context.PlayerSeasons)
            .Select(row => new
            {
                Key = EF.Property<Guid>(row, VersionedColumns.Key),
                PlayerId = EF.Property<Guid>(row, "PlayerId"),
                SeasonId = EF.Property<Guid>(row, "SeasonId"),
                TeamId = EF.Property<Guid>(row, "TeamId")
            })
            .ToListAsync(cancellationToken);
        var statRows = await context.Stats.OfKeys(ids).LatestOf(context.Stats)
            .Select(row => new
            {
                Key = EF.Property<Guid>(row, VersionedColumns.Key),
                SubjectId = EF.Property<Guid>(row, "SubjectId"),
                StatTypeId = EF.Property<Guid>(row, "StatTypeId"),
                SeasonId = EF.Property<Guid>(row, "SeasonId")
            })
            .ToListAsync(cancellationToken);

        var membershipPlayers = await lookups.Players(membershipRows.Select(row => row.PlayerId), cancellationToken);
        var membershipSeasons = await lookups.Seasons(membershipRows.Select(row => row.SeasonId), cancellationToken);
        var membershipTeams = await lookups.Teams(membershipRows.Select(row => row.TeamId), cancellationToken);
        var statStatTypes = await lookups.StatTypes(statRows.Select(row => row.StatTypeId), cancellationToken);
        var statSeasons = await lookups.Seasons(statRows.Select(row => row.SeasonId), cancellationToken);
        var subjects = await lookups.SubjectNames(
            statRows.Select(row => (
                row.SubjectId,
                statStatTypes.Find(row.StatTypeId).Map(statType => statType.Scope).GetOrElse(StatScope.Player))),
            cancellationToken);
        var subjectScopes = statRows.ToDictionary(
            row => row.Key,
            row => statStatTypes.Find(row.StatTypeId).Map(statType => statType.Scope).GetOrElse(StatScope.Player));

        return
        [
            ..disciplines.Select(row => new AuditLabel(row.Key, row.Value.Name)),
            ..positions.Select(row => new AuditLabel(row.Key, row.Value.Name)),
            ..statTypes.Select(row => new AuditLabel(row.Key, row.Value.Name)),
            ..seasons.Select(row => new AuditLabel(row.Key, row.Value.Name)),
            ..teams.Select(row => new AuditLabel(row.Key, row.Value.Name)),
            ..players.Select(row => new AuditLabel(row.Key, row.Value.FullName)),
            ..membershipRows.Select(row => new AuditLabel(
                row.Key,
                string.Join(
                    Separator,
                    membershipPlayers.Find(row.PlayerId).Match<string?>(() => null, player => player.FullName),
                    membershipSeasons.Find(row.SeasonId).Match<string?>(() => null, season => season.Name),
                    membershipTeams.Find(row.TeamId).Match<string?>(() => null, team => team.Name)))),
            ..statRows.Select(row => new AuditLabel(
                row.Key,
                string.Join(
                    Separator,
                    subjects.GetValueOrDefault((row.SubjectId, subjectScopes[row.Key]))?.Name,
                    statStatTypes.Find(row.StatTypeId).Match<string?>(() => null, statType => statType.Name),
                    statSeasons.Find(row.SeasonId).Match<string?>(() => null, season => season.Name))))
        ];
    }
}
