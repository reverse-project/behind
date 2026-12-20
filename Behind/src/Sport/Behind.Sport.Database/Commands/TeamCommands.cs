using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Sport.Database.Commands;

public sealed class TeamCommands(ISportContext context, IModuleFiles files) : SportCommands<Team, TeamDraft>(context)
{
    private Option<Discipline> _discipline;

    protected override Team Build(TeamDraft draft)
    {
        var entity = new Team(
            draft.Name,
            draft.ShortName,
            draft.City,
            draft.Country,
            draft.FoundedYear,
            draft.Description)
        {
            Discipline = _discipline.Match(
                () => throw new InvalidOperationException("Team discipline was not validated."),
                value => value)
        };
        WithShadow(entity, "DisciplineId", draft.DisciplineId);
        WithShadow(entity, "LogoId", draft.LogoId);
        return entity;
    }

    protected override async Task<Option<string>> Validate(Guid key, TeamDraft draft, CancellationToken cancellationToken)
    {
        _discipline = await Active(Sport.Disciplines, draft.DisciplineId, cancellationToken);
        return await FirstRejection(
            () => Task.FromResult(Reject(_discipline.IsNone(), SportRejections.UnknownReference)),
            async () => Reject(
                draft.LogoId is { } logo && !await files.Exists(SportFileTypes.Teams, logo, cancellationToken),
                SportRejections.UnknownImage));
    }

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken) =>
        await IsReferencedBy(Sport.PlayerSeasons, membership => EF.Property<Guid>(membership, "TeamId") == key, cancellationToken)
        || await IsReferencedBy(Sport.Stats, stat => EF.Property<Guid>(stat, "SubjectId") == key, cancellationToken);

    protected override Task Saved(VersionedKey<Guid> id, TeamDraft draft, CancellationToken cancellationToken) =>
        files.Attach(SportFileTypes.Teams, id.Key, draft.LogoId.ToOption().AsEnumerable().ToList(), cancellationToken);
}
