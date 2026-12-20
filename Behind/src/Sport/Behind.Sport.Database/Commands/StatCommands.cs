using Behind.Common;
using Behind.Common.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Sport.Database.Commands;

public sealed class StatCommands(ISportContext context) : SportCommands<Stat, StatDraft>(context)
{
    private Season? _season;
    private StatType? _statType;
    private Option<Player> _player;
    private Option<Team> _team;

    protected override Stat Build(StatDraft draft)
    {
        var entity = new Stat(draft.Value)
        {
            Season = _season!,
            StatType = _statType!,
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
        var season = await Active(Sport.Seasons, draft.SeasonId, cancellationToken);
        var statType = await Active(Sport.StatTypes, draft.StatTypeId, cancellationToken);
        _season = season.Match(() => null, value => value);
        _statType = statType.Match(() => null, value => value);
        _player = None;
        _team = None;
        if (!statType.IsNone())
        {
            var scope = statType.Match(() => throw new InvalidOperationException(), value => value.Scope);
            if (scope == StatScope.Player)
            {
                _player = await Active(Sport.Players, draft.SubjectId, cancellationToken);
            }
            else
            {
                _team = await Active(Sport.Teams, draft.SubjectId, cancellationToken);
            }
        }
        var subjectDiscipline = await statType.Match(
            () => Task.FromResult<Option<Guid>>(None),
            found => SubjectDiscipline(found.Scope, draft.SubjectId, cancellationToken));

        if (season.IsNone() || statType.IsNone() || subjectDiscipline.IsNone())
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
        var exists = players
            ? ! (await Active(Sport.Players, subjectId, cancellationToken)).IsNone()
            : ! (await Active(Sport.Teams, subjectId, cancellationToken)).IsNone();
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
