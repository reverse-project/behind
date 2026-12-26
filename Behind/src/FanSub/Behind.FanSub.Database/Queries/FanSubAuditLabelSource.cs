using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubAuditLabelSource(IFanSubContext context) : IAuditLabelSource
{
    public async Task<IReadOnlyList<AuditLabel>> LabelsAsync(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default)
    {
        using var scope = context.SoftDelete.IncludeDeleted();
        var properties = await context.IntellectualProperties.LatestOf(context.IntellectualProperties).OfKeys(ids)
            .Select(entity => new AuditLabel(EF.Property<Guid>(entity, VersionedColumns.Key), entity.Name))
            .ToListAsync(cancellationToken);
        var works = await context.Works.LatestOf(context.Works).OfKeys(ids)
            .Select(entity => new AuditLabel(EF.Property<Guid>(entity, VersionedColumns.Key), entity.Name))
            .ToListAsync(cancellationToken);
        var wikiPages = await context.WikiPages.LatestOf(context.WikiPages).OfKeys(ids)
            .Select(entity => new AuditLabel(EF.Property<Guid>(entity, VersionedColumns.Key), entity.Title))
            .ToListAsync(cancellationToken);
        var units = await context.WorkUnits.LatestOf(context.WorkUnits).OfKeys(ids)
            .Select(entity => new AuditLabel(EF.Property<Guid>(entity, VersionedColumns.Key), entity.Name))
            .ToListAsync(cancellationToken);
        var groups = await context.WorkGroups.LatestOf(context.WorkGroups).OfKeys(ids)
            .Select(entity => new AuditLabel(EF.Property<Guid>(entity, VersionedColumns.Key), entity.Name))
            .ToListAsync(cancellationToken);
        var relationshipRows = await context.WorkRelationships.LatestOf(context.WorkRelationships).OfKeys(ids)
            .Select(entity => new
            {
                Id = EF.Property<Guid>(entity, VersionedColumns.Key),
                entity.Kind
            })
            .ToListAsync(cancellationToken);
        var relationships = relationshipRows
            .Select(entity => new AuditLabel(entity.Id, entity.Kind.ToString()))
            .ToList();
        var genres = await context.Genres.LatestOf(context.Genres).OfKeys(ids)
            .Select(entity => new AuditLabel(EF.Property<Guid>(entity, VersionedColumns.Key), entity.Name))
            .ToListAsync(cancellationToken);
        var catalogAliases = await context.CatalogAliases.LatestOf(context.CatalogAliases).OfKeys(ids)
            .Select(entity => new
            {
                Id = EF.Property<Guid>(entity, VersionedColumns.Key),
                entity.Name,
                OwnerScope = EF.Property<string>(entity, "OwnerScope")
            })
            .ToListAsync(cancellationToken);
        var aliases = catalogAliases
            .Select(alias => new AuditLabel(alias.Id, $"{alias.Name} ({alias.OwnerScope} alias)"))
            .ToList();
        var catalogLinks = await context.CatalogLinks.LatestOf(context.CatalogLinks).OfKeys(ids)
            .Select(link => new
            {
                Id = EF.Property<Guid>(link, VersionedColumns.Key),
                link.Label,
                link.Kind
            })
            .ToListAsync(cancellationToken);
        var linkLabels = catalogLinks
            .Select(link => new AuditLabel(link.Id, $"{link.Label} ({link.Kind})"))
            .ToList();
        var propertyGenres = await context.IntellectualPropertyGenres
            .LatestOf(context.IntellectualPropertyGenres).OfKeys(ids)
            .Select(entity => new AuditLabel(
                EF.Property<Guid>(entity, VersionedColumns.Key),
                "Intellectual property genre assignment"))
            .ToListAsync(cancellationToken);
        var workGenres = await context.WorkGenres.LatestOf(context.WorkGenres).OfKeys(ids)
            .Select(entity => new AuditLabel(
                EF.Property<Guid>(entity, VersionedColumns.Key),
                "Work genre assignment"))
            .ToListAsync(cancellationToken);
        var teams = await context.FanSubTeams.LatestOf(context.FanSubTeams).OfKeys(ids)
            .Select(entity => new AuditLabel(EF.Property<Guid>(entity, VersionedColumns.Key), entity.FullName))
            .ToListAsync(cancellationToken);
        var teamRegistrations = await context.FanSubTeamRegistrationRequests
            .LatestOf(context.FanSubTeamRegistrationRequests)
            .OfKeys(ids)
            .Join(
                context.FanSubTeams,
                request => new
                {
                    TeamId = EF.Property<Guid>(request, "TeamId"),
                    TeamVersion = EF.Property<long>(request, "TeamVersion")
                },
                team => new
                {
                    TeamId = EF.Property<Guid>(team, VersionedColumns.Key),
                    TeamVersion = EF.Property<long>(team, VersionedColumns.Version)
                },
                (request, team) => new AuditLabel(
                    EF.Property<Guid>(request, VersionedColumns.Key),
                    $"{team.ShortCode} registration request"))
            .ToListAsync(cancellationToken);
        var releaseSubmissions = await context.FanSubReleaseSubmissions
            .LatestOf(context.FanSubReleaseSubmissions)
            .OfKeys(ids)
            .Join(
                context.Releases,
                submission => new
                {
                    ReleaseId = EF.Property<Guid>(submission, "ReleaseId"),
                    ReleaseVersion = EF.Property<long>(submission, "ReleaseVersion")
                },
                release => new
                {
                    ReleaseId = EF.Property<Guid>(release, VersionedColumns.Key),
                    ReleaseVersion = EF.Property<long>(release, VersionedColumns.Version)
                },
                (submission, release) => new AuditLabel(
                    EF.Property<Guid>(submission, VersionedColumns.Key),
                    $"{release.Locale} release submission"))
            .ToListAsync(cancellationToken);
        var teamMemberships = await context.ReleaseTeamMemberships
            .LatestOf(context.ReleaseTeamMemberships).OfKeys(ids)
            .Join(
                context.FanSubTeams,
                membership => new
                {
                    TeamId = EF.Property<Guid>(membership, "TeamId"),
                    TeamVersion = EF.Property<long>(membership, "TeamVersion")
                },
                team => new
                {
                    TeamId = EF.Property<Guid>(team, VersionedColumns.Key),
                    TeamVersion = EF.Property<long>(team, VersionedColumns.Version)
                },
                (membership, team) => new AuditLabel(
                    EF.Property<Guid>(membership, VersionedColumns.Key),
                    $"{team.ShortCode} release membership"))
            .ToListAsync(cancellationToken);
        var teamAccountLinks = await context.FanSubTeamMemberAccountLinks
            .LatestOf(context.FanSubTeamMemberAccountLinks)
            .OfKeys(ids)
            .Join(
                context.FanSubTeams,
                link => new
                {
                    TeamId = EF.Property<Guid>(link, "TeamId"),
                    TeamVersion = EF.Property<long>(link, "TeamVersion")
                },
                team => new
                {
                    TeamId = EF.Property<Guid>(team, VersionedColumns.Key),
                    TeamVersion = EF.Property<long>(team, VersionedColumns.Version)
                },
                (link, team) => new AuditLabel(
                    EF.Property<Guid>(link, VersionedColumns.Key),
                    $"{team.ShortCode} member account link"))
            .ToListAsync(cancellationToken);
        var subscriptions = await context.Context.Set<FanSubWorkSubscription>()
            .LatestOf(context.Context.Set<FanSubWorkSubscription>()).OfKeys(ids)
            .Join(context.Works.LatestOf(context.Works),
                subscription => EF.Property<Guid>(subscription, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (subscription, work) => new AuditLabel(
                    EF.Property<Guid>(subscription, VersionedColumns.Key), $"{work.Name} subscription"))
            .ToListAsync(cancellationToken);

        return properties.Concat(works).Concat(units).Concat(groups).Concat(relationships)
            .Concat(genres).Concat(propertyGenres).Concat(workGenres).Concat(teams).Concat(teamRegistrations)
            .Concat(releaseSubmissions).Concat(teamMemberships).Concat(teamAccountLinks).Concat(aliases)
            .Concat(linkLabels).Concat(wikiPages).Concat(subscriptions)
            .Select(label => label with { Label = label.Label.Shortened(80) })
            .ToList();
    }
}
