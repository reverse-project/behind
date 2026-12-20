using Behind.Common;
using Behind.Common.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Sport.Database.Commands;

public sealed class PlayerCommands(ISportContext context) : SportCommands<Player, PlayerDraft>(context)
{
    private Discipline? _discipline;
    private Option<Position> _position;

    protected override Player Build(PlayerDraft draft)
    {
        var entity = new Player(
            draft.FirstName,
            draft.LastName,
            draft.BirthDate,
            draft.Nationality,
            draft.HeightCm,
            draft.WeightKg,
            draft.DominantSide,
            draft.Biography)
        {
            Discipline = _discipline!,
            Position = _position
        };
        WithShadow(entity, "DisciplineId", draft.DisciplineId);
        WithShadow(entity, "PositionId", draft.PositionId);
        return entity;
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        PlayerDraft draft,
        CancellationToken cancellationToken)
    {
        var discipline = await Active(Sport.Disciplines, draft.DisciplineId, cancellationToken);
        _discipline = discipline.Match(() => null, value => value);
        return await FirstRejection(
            () => Task.FromResult(Reject(discipline.IsNone(), SportRejections.UnknownReference)),
            () => PositionRejection(draft, cancellationToken));
    }

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken) =>
        await IsReferencedBy(Sport.PlayerSeasons, membership => EF.Property<Guid>(membership, "PlayerId") == key, cancellationToken)
        || await IsReferencedBy(Sport.Stats, stat => EF.Property<Guid>(stat, "SubjectId") == key, cancellationToken);

    private async Task<Option<string>> PositionRejection(PlayerDraft draft, CancellationToken cancellationToken)
    {
        _position = None;
        if (draft.PositionId is null)
        {
            return None;
        }

        var position = await Active(Sport.Positions, draft.PositionId, cancellationToken);
        _position = position;

        if (position.IsNone())
        {
            return Some(SportRejections.UnknownReference);
        }
        var disciplineId = await Sport.ActiveLatest(Sport.Positions).OfKey(draft.PositionId.Value)
            .Select(row => EF.Property<Guid>(row, "DisciplineId")).SingleAsync(cancellationToken);
        return Reject(disciplineId != draft.DisciplineId, SportRejections.Mismatch);
    }
}
