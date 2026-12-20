using Behind.Common;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Sport.Database.Commands;

public sealed class SeasonCommands(ISportContext context) : SportCommands<Season, SeasonDraft>(context)
{
    private Option<Discipline> _discipline;

    protected override Season Build(SeasonDraft draft)
    {
        var entity = new Season(draft.Name, draft.StartsOn, draft.EndsOn)
        {
            Discipline = _discipline.Match(
                () => throw new InvalidOperationException("Season discipline was not validated."),
                value => value)
        };
        return WithShadow(entity, "DisciplineId", draft.DisciplineId);
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        SeasonDraft draft,
        CancellationToken cancellationToken)
    {
        _discipline = await Active(Sport.Disciplines, draft.DisciplineId, cancellationToken);
        return await FirstRejection(
            () => Task.FromResult(Reject(_discipline.IsNone(), SportRejections.UnknownReference)),
            () => Task.FromResult(Reject(
                draft.StartsOn is { } starts && draft.EndsOn is { } ends && ends < starts,
                SportRejections.InvalidRange)));
    }

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken) =>
        await IsReferencedBy(Sport.PlayerSeasons, membership => EF.Property<Guid>(membership, "SeasonId") == key, cancellationToken)
        || await IsReferencedBy(Sport.Stats, stat => EF.Property<Guid>(stat, "SeasonId") == key, cancellationToken);
}
