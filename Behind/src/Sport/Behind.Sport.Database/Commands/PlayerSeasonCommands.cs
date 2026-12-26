using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Sport.Database.Commands;

public sealed class PlayerSeasonCommands(ISportContext context, IModuleFiles files)
    : SportCommands<PlayerSeason, PlayerSeasonDraft>(context)
{
    private Option<Player> _player;
    private Option<Season> _season;
    private Option<Team> _team;

    protected override PlayerSeason Build(PlayerSeasonDraft draft)
    {
        var entity = new PlayerSeason(draft.ShirtNumber)
        {
            Player = _player.Match(() => throw new InvalidOperationException("Player was not validated."), value => value),
            Season = _season.Match(() => throw new InvalidOperationException("Season was not validated."), value => value),
            Team = _team.Match(() => throw new InvalidOperationException("Team was not validated."), value => value)
        };
        WithShadow(entity, "PlayerId", draft.PlayerId);
        WithShadow(entity, "SeasonId", draft.SeasonId);
        WithShadow(entity, "TeamId", draft.TeamId);
        WithShadow(entity, "PictureId", draft.PictureId);
        return entity;
    }

    protected override Task<Option<string>> Validate(
        Guid key,
        PlayerSeasonDraft draft,
        CancellationToken cancellationToken) =>
        FirstRejection(
            () => ReferenceRejection(draft, cancellationToken),
            async () => Reject(
                await Sport.ActiveLatest(Sport.PlayerSeasons)
                    .AnyAsync(
                        membership => EF.Property<Guid>(membership, "PlayerId") == draft.PlayerId
                                      && EF.Property<Guid>(membership, "SeasonId") == draft.SeasonId
                                      && EF.Property<Guid>(membership, VersionedColumns.Key) != key,
                        cancellationToken),
                SportRejections.Duplicate),
            async () => Reject(
                draft.PictureId is { } picture
                && !await files.Exists(SportFileTypes.Players, picture, cancellationToken),
                SportRejections.UnknownImage));

    protected override Task Saved(
        VersionedKey<Guid> id,
        PlayerSeasonDraft draft,
        CancellationToken cancellationToken) =>
        files.Attach(
            SportFileTypes.Players,
            draft.PlayerId,
            draft.PictureId.ToOption().AsEnumerable().ToList(),
            cancellationToken);

    private async Task<Option<string>> ReferenceRejection(
        PlayerSeasonDraft draft,
        CancellationToken cancellationToken)
    {
        _player = await Active(Sport.Players, draft.PlayerId, cancellationToken);
        _season = await Active(Sport.Seasons, draft.SeasonId, cancellationToken);
        _team = await Active(Sport.Teams, draft.TeamId, cancellationToken);

        if (_player.IsNone() || _season.IsNone() || _team.IsNone())
        {
            return Some(SportRejections.UnknownReference);
        }
        var playerDiscipline = await Sport.ActiveLatest(Sport.Players).OfKey(draft.PlayerId)
            .Select(row => EF.Property<Guid>(row, "DisciplineId")).SingleAsync(cancellationToken);
        var seasonDiscipline = await Sport.ActiveLatest(Sport.Seasons).OfKey(draft.SeasonId)
            .Select(row => EF.Property<Guid>(row, "DisciplineId")).SingleAsync(cancellationToken);
        var teamDiscipline = await Sport.ActiveLatest(Sport.Teams).OfKey(draft.TeamId)
            .Select(row => EF.Property<Guid>(row, "DisciplineId")).SingleAsync(cancellationToken);

        return Reject(new[] { playerDiscipline, seasonDiscipline, teamDiscipline }.Distinct().Count() > 1, SportRejections.Mismatch);
    }
}
