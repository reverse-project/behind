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
    private Player? _player;
    private Season? _season;
    private Team? _team;

    protected override PlayerSeason Build(PlayerSeasonDraft draft)
    {
        var entity = new PlayerSeason(draft.ShirtNumber)
        {
            Player = _player!,
            Season = _season!,
            Team = _team!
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
        var player = await Active(Sport.Players, draft.PlayerId, cancellationToken);
        var season = await Active(Sport.Seasons, draft.SeasonId, cancellationToken);
        var team = await Active(Sport.Teams, draft.TeamId, cancellationToken);

        _player = player.Match(() => null, value => value);
        _season = season.Match(() => null, value => value);
        _team = team.Match(() => null, value => value);
        if (player.IsNone() || season.IsNone() || team.IsNone())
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
