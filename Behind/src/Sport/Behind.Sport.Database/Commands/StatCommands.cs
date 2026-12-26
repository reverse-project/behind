using Behind.Common;
using Behind.Common.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Sport.Database.Commands;

public sealed class StatCommands(ISportContext context) : SportCommands<Stat, StatDraft>(context)
{
    private Option<Season> _season;
    private Option<StatType> _statType;
    private Option<Player> _player;
    private Option<Team> _team;

    protected override Stat Build(StatDraft draft)
    {
        var entity = new Stat(draft.Value)
        {
            Season = _season.Match(() => throw new InvalidOperationException("Stat season was not validated."), value => value),
            StatType = _statType.Match(() => throw new InvalidOperationException("Stat type was not validated."), value => value),
            Player = _player,
            Team = _team
        };
        WithShadow(entity, "SeasonId", draft.SeasonId);
        WithShadow(entity, "StatTypeId", draft.StatTypeId);
        WithShadow(entity, "SubjectId", draft.SubjectId);
        return entity;
    }

    protected override Task<Option<string>> Validate(Guid key, StatDraft draft, CancellationToken cancellationToken) =>
        FirstRejection(
            () => ReferenceRejection(draft, cancellationToken),
            async () => Reject(
                await Sport.ActiveLatest(Sport.Stats)
                    .AnyAsync(
                        stat => EF.Property<Guid>(stat, "SeasonId") == draft.SeasonId
                                && EF.Property<Guid>(stat, "StatTypeId") == draft.StatTypeId
                                && EF.Property<Guid>(stat, "SubjectId") == draft.SubjectId
                                && EF.Property<Guid>(stat, VersionedColumns.Key) != key,
                        cancellationToken),
                SportRejections.Duplicate));

    private async Task<Option<string>> ReferenceRejection(StatDraft draft, CancellationToken cancellationToken)
    {
        _season = await Active(Sport.Seasons, draft.SeasonId, cancellationToken);
        _statType = await Active(Sport.StatTypes, draft.StatTypeId, cancellationToken);
        _player = None;
        _team = None;
        var subjectDiscipline = await _statType.Match(
            () => Task.FromResult<Option<Guid>>(None),
            found => SubjectDiscipline(found.Scope, draft.SubjectId, cancellationToken));

        if (_season.IsNone() || _statType.IsNone() || subjectDiscipline.IsNone())
        {
            return Some(SportRejections.UnknownReference);
        }
        var seasonDiscipline = await Sport.ActiveLatest(Sport.Seasons).OfKey(draft.SeasonId)
            .Select(row => EF.Property<Guid>(row, "DisciplineId")).SingleAsync(cancellationToken);
        var typeDiscipline = await Sport.ActiveLatest(Sport.StatTypes).OfKey(draft.StatTypeId)
            .Select(row => EF.Property<Guid>(row, "DisciplineId")).SingleAsync(cancellationToken);
        var subject = subjectDiscipline.Match(() => throw new InvalidOperationException(), value => value);
        return Reject(new[] { seasonDiscipline, typeDiscipline, subject }.Distinct().Count() > 1, SportRejections.Mismatch);
    }

    private async Task<Option<Guid>> SubjectDiscipline(
        StatScope scope,
        Guid subjectId,
        CancellationToken cancellationToken)
    {
        var players = scope == StatScope.Player;
        if (players)
        {
            _player = await Active(Sport.Players, subjectId, cancellationToken);
        }
        else
        {
            _team = await Active(Sport.Teams, subjectId, cancellationToken);
        }
        var exists = players ? !_player.IsNone() : !_team.IsNone();
        if (!exists)
        {
            return None;
        }
        var disciplineId = players
            ? await Sport.ActiveLatest(Sport.Players).OfKey(subjectId)
                .Select(player => (Guid?)EF.Property<Guid>(player, "DisciplineId")).SingleOrDefaultAsync(cancellationToken)
            : await Sport.ActiveLatest(Sport.Teams).OfKey(subjectId)
                .Select(team => (Guid?)EF.Property<Guid>(team, "DisciplineId")).SingleOrDefaultAsync(cancellationToken);
        return disciplineId.ToOption();
    }
}
