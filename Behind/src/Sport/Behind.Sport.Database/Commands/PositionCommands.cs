using Behind.Common;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Sport.Database.Commands;

public sealed class PositionCommands(ISportContext context) : SportCommands<Position, PositionDraft>(context)
{
    private Option<Discipline> _discipline;

    protected override Position Build(PositionDraft draft)
    {
        var entity = new Position(draft.Name, draft.Abbreviation, draft.SortOrder)
        {
            Discipline = _discipline.Match(
                () => throw new InvalidOperationException("Position discipline was not validated."),
                value => value)
        };
        return WithShadow(entity, "DisciplineId", draft.DisciplineId);
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        PositionDraft draft,
        CancellationToken cancellationToken)
    {
        _discipline = await Active(Sport.Disciplines, draft.DisciplineId, cancellationToken);
        return Reject(_discipline.IsNone(), SportRejections.UnknownReference);
    }

    protected override Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken) =>
        IsReferencedBy(Sport.Players, player => EF.Property<Guid?>(player, "PositionId") == key, cancellationToken);
}
