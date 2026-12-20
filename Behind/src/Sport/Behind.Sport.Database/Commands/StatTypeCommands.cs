using Behind.Common;
using Behind.Common.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Sport.Database.Commands;

public sealed class StatTypeCommands(ISportContext context) : SportCommands<StatType, StatTypeDraft>(context)
{
    private Option<Discipline> _discipline;

    protected override StatType Build(StatTypeDraft draft)
    {
        var entity = new StatType(draft.Name, draft.Abbreviation, draft.Scope, draft.HigherIsBetter)
        {
            Discipline = _discipline.Match(
                () => throw new InvalidOperationException("Stat type discipline was not validated."),
                value => value)
        };
        return WithShadow(entity, "DisciplineId", draft.DisciplineId);
    }

    protected override async Task<Option<string>> Validate(
        Guid key,
        StatTypeDraft draft,
        CancellationToken cancellationToken)
    {
        _discipline = await Active(Sport.Disciplines, draft.DisciplineId, cancellationToken);
        return await FirstRejection(
            () => Task.FromResult(Reject(_discipline.IsNone(), SportRejections.UnknownReference)),
            async () => Reject(
                await ScopeChangesUsedStats(key, draft, cancellationToken),
                SportRejections.Mismatch));
    }

    protected override Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken) =>
        IsReferencedBy(Sport.Stats, stat => EF.Property<Guid>(stat, "StatTypeId") == key, cancellationToken);

    private async Task<bool> ScopeChangesUsedStats(
        Guid key,
        StatTypeDraft draft,
        CancellationToken cancellationToken)
    {
        var current = await Active(Sport.StatTypes, key, cancellationToken);

        return current.Match(() => false, existing => existing.Scope != draft.Scope)
               && await Sport.ActiveLatest(Sport.Stats).AnyAsync(stat => EF.Property<Guid>(stat, "StatTypeId") == key, cancellationToken);
    }
}
