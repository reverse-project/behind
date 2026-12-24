using System.Collections.Immutable;
using System.Text;
using System.Text.RegularExpressions;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.FanSub.Database.Aggregates;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.Database.Queries;

public sealed class FanSubCatalogQueries(IFanSubContext context) : IFanSubCatalogQueries
{
    private static readonly Lazy<ImmutableDictionary<Rune, ImmutableArray<Rune>>> CaseVariants = new(() =>
    {
        var groups = new Dictionary<Rune, List<Rune>>();
        for (var value = 0; value <= 0x10ffff; value++)
        {
            if (!Rune.IsValid(value))
            {
                continue;
            }
            var rune = new Rune(value);
            var upper = Rune.ToUpperInvariant(rune);
            if (rune == upper)
            {
                continue;
            }
            if (!groups.TryGetValue(upper, out var variants))
            {
                variants = [upper];
                groups.Add(upper, variants);
            }
            variants.Add(rune);
        }
        return groups.ToImmutableDictionary(group => group.Key, group => group.Value.ToImmutableArray());
    });

    public async Task<Option<IntellectualPropertyListing>> FindIntellectualProperty(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var row = await InState(context.IntellectualProperties, DeletionState.Active)
            .OfKey(id)
            .Select(property => new IntellectualPropertyListing(
                EF.Property<Guid>(property, VersionedColumns.Key),
                EF.Property<long>(property, VersionedColumns.Version),
                property.Name,
                property.Description,
                EF.Property<Guid?>(property, IntellectualPropertyConfiguration.HeaderImageIdProperty),
                false,
                EF.Property<Guid?>(property, IntellectualPropertyConfiguration.CoverImageIdProperty)))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? None : Some(row);
    }

    public async Task<Option<IntellectualPropertyListing>> FindPublicIntellectualProperty(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var row = await PublicCatalogProperties()
            .OfKey(id)
            .Select(property => new IntellectualPropertyListing(
                EF.Property<Guid>(property, VersionedColumns.Key),
                EF.Property<long>(property, VersionedColumns.Version),
                property.Name,
                property.Description,
                EF.Property<Guid?>(property, IntellectualPropertyConfiguration.HeaderImageIdProperty),
                false,
                EF.Property<Guid?>(property, IntellectualPropertyConfiguration.CoverImageIdProperty)))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? None : Some(row);
    }

    public async Task<Option<PublicIntellectualPropertyCatalogListing>> FindPublicIntellectualPropertyCatalog(
        Guid id,
        CancellationToken cancellationToken = default,
        Option<Guid> teamId = default)
    {
        var property = (await FindPublicIntellectualProperty(id, cancellationToken)).ToNullable();
        if (property is null)
        {
            return None;
        }

        var properties = InState(context.IntellectualProperties, DeletionState.Active);
        var works = InState(context.Works, DeletionState.Active);
        var unitEntities = InState(context.WorkUnits, DeletionState.Active);
        var genres = InState(context.Genres, DeletionState.Active);
        var intellectualPropertyAliases = await InState(context.CatalogAliases, DeletionState.Active)
            .Where(alias => EF.Property<Guid>(alias, "OwnerId") == id
                            && EF.Property<string>(alias, "OwnerScope")
                            == CatalogAliasOwnerScope.IntellectualProperty.ToString())
            .OrderBy(alias => alias.Name.ToLower())
            .ThenBy(alias => EF.Property<Guid>(alias, VersionedColumns.Key))
            .Select(alias => alias.Name)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var intellectualPropertyGenres = await InState(context.IntellectualPropertyGenres, DeletionState.Active)
            .Where(assignment => EF.Property<Guid>(assignment, "IntellectualPropertyId") == id)
            .Join(
                genres,
                assignment => EF.Property<Guid>(assignment, "GenreId"),
                genre => EF.Property<Guid>(genre, VersionedColumns.Key),
                (_, genre) => genre.Name)
            .Distinct()
            .OrderBy(name => name.ToLower())
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var catalogWorks = works.Where(work => EF.Property<Guid>(work, "IntellectualPropertyId") == id);
        catalogWorks = teamId.Match(
            () => catalogWorks,
            selectedTeam =>
            {
                var matchingWorkIds = PublicTeamReleaseRows()
                    .Where(release => release.TeamId == selectedTeam)
                    .Select(release => release.WorkId);
                return catalogWorks.Where(work => matchingWorkIds.Contains(EF.Property<Guid>(work, VersionedColumns.Key)));
            });
        var workRows = await catalogWorks
            .OrderBy(work => work.Name.ToLower())
            .ThenBy(work => EF.Property<Guid>(work, VersionedColumns.Key))
            .Select(work => new
            {
                Id = EF.Property<Guid>(work, VersionedColumns.Key),
                work.Name,
                work.Description,
                work.Kind,
                work.Status,
                CoverImageId = EF.Property<Guid?>(work, IntellectualPropertyConfiguration.CoverImageIdProperty)
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var workIds = workRows.Select(work => work.Id).ToArray();
        if (workIds.Length == 0)
        {
            return Some(new PublicIntellectualPropertyCatalogListing(
                property,
                intellectualPropertyAliases,
                intellectualPropertyGenres,
                []));
        }

        var workAliases = await InState(context.CatalogAliases, DeletionState.Active)
            .Where(alias => workIds.Contains(EF.Property<Guid>(alias, "OwnerId"))
                            && EF.Property<string>(alias, "OwnerScope")
                            == CatalogAliasOwnerScope.Work.ToString())
            .OrderBy(alias => alias.Name.ToLower())
            .ThenBy(alias => EF.Property<Guid>(alias, VersionedColumns.Key))
            .Select(alias => new
            {
                OwnerId = EF.Property<Guid>(alias, "OwnerId"),
                alias.Name
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var workGenreRows = await InState(context.WorkGenres, DeletionState.Active)
            .Where(assignment => workIds.Contains(EF.Property<Guid>(assignment, "WorkId")))
            .Join(
                genres,
                assignment => EF.Property<Guid>(assignment, "GenreId"),
                genre => EF.Property<Guid>(genre, VersionedColumns.Key),
                (assignment, genre) => new
                {
                    WorkId = EF.Property<Guid>(assignment, "WorkId"),
                    genre.Name
                })
            .Distinct()
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var unitRows = await unitEntities
            .Where(unit => workIds.Contains(EF.Property<Guid>(unit, "WorkId")))
            .OrderBy(unit => EF.Property<Guid>(unit, "WorkId"))
            .ThenBy(unit => unit.Position)
            .ThenBy(unit => EF.Property<Guid>(unit, VersionedColumns.Key))
            .Select(unit => new
            {
                Id = EF.Property<Guid>(unit, VersionedColumns.Key),
                WorkId = EF.Property<Guid>(unit, "WorkId"),
                GroupId = EF.Property<Guid?>(unit, "WorkGroupId"),
                unit.Name,
                unit.Position,
                unit.IsFiller,
                CoverImageId = EF.Property<Guid?>(unit, IntellectualPropertyConfiguration.CoverImageIdProperty)
            })
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var groupOwnerIds = workRows
            .Where(work => work.Kind is WorkKind.Manga or WorkKind.AnimeSeries or WorkKind.LightNovel or WorkKind.VisualNovel)
            .Select(work => work.Id).ToArray();
        var groups = await InState(context.WorkGroups, DeletionState.Active)
            .Where(group => groupOwnerIds.Contains(EF.Property<Guid>(group, "WorkId")))
            .OrderBy(group => group.Position)
            .ThenBy(group => EF.Property<Guid>(group, VersionedColumns.Key))
            .Select(group => new
            {
                Id = EF.Property<Guid>(group, VersionedColumns.Key),
                WorkId = EF.Property<Guid>(group, "WorkId"),
                group.Name,
                group.Position,
                TotalUnits = EF.Property<int?>(group, "TotalUnits"),
                CoverImageId = EF.Property<Guid?>(group, IntellectualPropertyConfiguration.CoverImageIdProperty)
            }).AsNoTracking().ToListAsync(cancellationToken);
        var publishedReleases = await FilterPublicReleasesByTeam(PublicReleaseRows(), teamId)
            .Where(release => release.IntellectualPropertyId == id)
            .OrderBy(release => release.Locale)
            .ThenBy(release => release.Id)
            .Select(release => new PublicCatalogReleaseListing(
                release.WorkUnitId,
                release.Id,
                release.Locale))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var relationships = await InState(context.WorkRelationships, DeletionState.Active)
            .Where(relationship =>
                workIds.Contains(EF.Property<Guid>(relationship, "SourceWorkId"))
                || workIds.Contains(EF.Property<Guid>(relationship, "TargetWorkId")))
            .Join(
                works,
                relationship => EF.Property<Guid>(relationship, "SourceWorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (relationship, source) => new { Relationship = relationship, Source = source })
            .Join(
                works,
                row => EF.Property<Guid>(row.Relationship, "TargetWorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (row, target) => new { row.Relationship, row.Source, Target = target })
            .Join(
                properties,
                row => EF.Property<Guid>(row.Source, "IntellectualPropertyId"),
                owner => EF.Property<Guid>(owner, VersionedColumns.Key),
                (row, sourceOwner) => new { row.Relationship, row.Source, row.Target, SourceOwner = sourceOwner })
            .Join(
                properties,
                row => EF.Property<Guid>(row.Target, "IntellectualPropertyId"),
                owner => EF.Property<Guid>(owner, VersionedColumns.Key),
                (row, targetOwner) => new
                {
                    SourceId = EF.Property<Guid>(row.Source, VersionedColumns.Key),
                    SourceName = row.Source.Name,
                    SourceOwnerId = EF.Property<Guid>(row.SourceOwner, VersionedColumns.Key),
                    TargetId = EF.Property<Guid>(row.Target, VersionedColumns.Key),
                    TargetName = row.Target.Name,
                    TargetOwnerId = EF.Property<Guid>(targetOwner, VersionedColumns.Key),
                    row.Relationship.Kind
                })
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var workAliasesById = workAliases
            .GroupBy(alias => alias.OwnerId)
            .ToDictionary(group => group.Key, group => group.Select(alias => alias.Name).ToArray());
        var workGenresById = workIds.ToDictionary(workId => workId, _ => new HashSet<string>(StringComparer.Ordinal));
        foreach (var genre in intellectualPropertyGenres)
        {
            foreach (var workId in workIds)
            {
                workGenresById[workId].Add(genre);
            }
        }
        foreach (var genre in workGenreRows)
        {
            workGenresById[genre.WorkId].Add(genre.Name);
        }

        var unitsByWorkId = unitRows
            .GroupBy(unit => unit.WorkId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var groupsByWorkId = groups.GroupBy(group => group.WorkId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var unitReleases = publishedReleases
            .GroupBy(release => release.WorkUnitId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var relationshipsByWorkId = workIds.ToDictionary(
            workId => workId,
            _ => new List<PublicCatalogWorkRelationshipListing>());
        var workIdSet = workIds.ToHashSet();
        foreach (var relationship in relationships)
        {
            if (workIdSet.Contains(relationship.SourceId))
            {
                relationshipsByWorkId[relationship.SourceId].Add(new PublicCatalogWorkRelationshipListing(
                    relationship.TargetOwnerId,
                    relationship.TargetName,
                    relationship.Kind));
            }
            if (workIdSet.Contains(relationship.TargetId))
            {
                relationshipsByWorkId[relationship.TargetId].Add(new PublicCatalogWorkRelationshipListing(
                    relationship.SourceOwnerId,
                    relationship.SourceName,
                    relationship.Kind));
            }
        }

        var workListings = workRows.Select(work =>
        {
            var workUnits = unitsByWorkId.GetValueOrDefault(work.Id, [])
                .Select(unit => new PublicCatalogWorkUnitListing(
                    unit.Id,
                    unit.Name,
                    unit.Position,
                    unitReleases.GetValueOrDefault(unit.Id, []),
                    groups.Any(group => group.WorkId == work.Id && group.Id == unit.GroupId)
                        ? unit.GroupId : null,
                    unit.IsFiller,
                    unit.CoverImageId))
                .ToArray();
            var workGroups = groupsByWorkId.GetValueOrDefault(work.Id, [])
                .Select(group => new PublicCatalogWorkGroupListing(group.Id, group.Name, group.Position, group.TotalUnits, group.CoverImageId))
                .ToArray();
            return new PublicCatalogWorkListing(
                work.Name,
                work.Description,
                work.Kind,
                workAliasesById.GetValueOrDefault(work.Id, []),
                workGenresById[work.Id]
                    .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                relationshipsByWorkId[work.Id]
                    .OrderBy(relationship => relationship.RelatedWorkName, StringComparer.OrdinalIgnoreCase)
                    .ToArray(),
                workUnits,
                workGroups,
                work.Status,
                ReleasedProgress(workUnits, workGroups),
                work.Id,
                work.CoverImageId);
        })
            .ToArray();

        return Some(new PublicIntellectualPropertyCatalogListing(
            property,
            intellectualPropertyAliases,
            intellectualPropertyGenres,
            workListings));
    }

    private static ImmutableArray<WorkTranslationProgress> ReleasedProgress(
        IReadOnlyList<PublicCatalogWorkUnitListing> units,
        IReadOnlyList<PublicCatalogWorkGroupListing> groups)
    {
        int? total = null;
        if (groups.Count > 0 && groups.All(group => group.TotalUnits.HasValue)
            && units.All(unit => unit.GroupId.HasValue))
        {
            var sum = groups.Sum(group => (long)group.TotalUnits!.Value);
            if (sum <= int.MaxValue)
            {
                total = (int)sum;
            }
        }
        return units.SelectMany(unit => unit.Releases.Select(release => release.Locale))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(locale => locale, StringComparer.OrdinalIgnoreCase)
            .Select(locale => new WorkTranslationProgress(
                locale,
                Some(units.Count(unit => unit.Releases.Any(release =>
                    string.Equals(release.Locale, locale, StringComparison.OrdinalIgnoreCase)))),
                total.ToOption(),
                None,
                None))
            .ToImmutableArray();
    }

    public async Task<IReadOnlyList<IntellectualPropertyListing>> ResolvePublicIntellectualProperties(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        return await PublicIntellectualProperties()
            .OfKeys(ids)
            .OrderBy(property => property.Name.ToLower())
            .ThenBy(property => EF.Property<Guid>(property, VersionedColumns.Key))
            .Select(property => new IntellectualPropertyListing(
                EF.Property<Guid>(property, VersionedColumns.Key),
                EF.Property<long>(property, VersionedColumns.Version),
                property.Name,
                property.Description,
                EF.Property<Guid?>(property, IntellectualPropertyConfiguration.HeaderImageIdProperty),
                false,
                EF.Property<Guid?>(property, IntellectualPropertyConfiguration.CoverImageIdProperty)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<IntellectualPropertyListing>> SearchPublicIntellectualProperties(
        string query,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var term = query.Trim().ToLowerInvariant();
        if (term.Length == 0)
        {
            return [];
        }

        return await PublicIntellectualProperties()
            .Where(property => property.Name.ToLower().Contains(term))
            .OrderBy(property => property.Name.ToLower())
            .ThenBy(property => EF.Property<Guid>(property, VersionedColumns.Key))
            .Take(Math.Clamp(limit, 1, 50))
            .Select(property => new IntellectualPropertyListing(
                EF.Property<Guid>(property, VersionedColumns.Key),
                EF.Property<long>(property, VersionedColumns.Version),
                property.Name,
                property.Description,
                EF.Property<Guid?>(property, IntellectualPropertyConfiguration.HeaderImageIdProperty),
                false,
                EF.Property<Guid?>(property, IntellectualPropertyConfiguration.CoverImageIdProperty)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public Task<PagedResult<IntellectualPropertyListing>> ListPublicIntellectualProperties(
        ListRequest request,
        CancellationToken cancellationToken = default,
        PublicCatalogFilters filters = default)
    {
        var rows = PublicCatalogProperties();
        var term = request.Search.Map(value => value.Trim().ToLowerInvariant());
        rows = term.Match(
            () => rows,
            value => string.IsNullOrEmpty(value)
                ? rows
                : rows.Where(property => property.Name.ToLower().Contains(value)));
        var works = InState(context.Works, DeletionState.Active);
        var matchingWorks = filters.Kind.Match(
            () => works,
            kind => works.Where(work => work.Kind == kind));
        matchingWorks = filters.Status.Match(
            () => matchingWorks,
            status => matchingWorks.Where(work => work.Status == status));
        var requiresWork = !filters.Team.IsNone() || !filters.TeamId.IsNone()
                           || !filters.Kind.IsNone() || !filters.Status.IsNone();
        rows = filters.Genre.Map(value => value.Trim().ToLowerInvariant()).Match(
            () => rows,
            genre =>
            {
                var matchingGenres = InState(context.Genres, DeletionState.Active)
                    .Where(item => item.Name.ToLower().Contains(genre))
                    .Select(item => EF.Property<Guid>(item, VersionedColumns.Key));
                var propertyOwners = InState(context.IntellectualPropertyGenres, DeletionState.Active)
                    .Where(assignment => matchingGenres.Contains(EF.Property<Guid>(assignment, "GenreId")))
                    .Select(assignment => EF.Property<Guid>(assignment, "IntellectualPropertyId"));
                var genreWorkIds = InState(context.WorkGenres, DeletionState.Active)
                    .Where(assignment => matchingGenres.Contains(EF.Property<Guid>(assignment, "GenreId")))
                    .Select(assignment => EF.Property<Guid>(assignment, "WorkId"));
                matchingWorks = matchingWorks.Where(work =>
                    propertyOwners.Contains(EF.Property<Guid>(work, "IntellectualPropertyId"))
                    || genreWorkIds.Contains(EF.Property<Guid>(work, VersionedColumns.Key)));
                if (requiresWork)
                {
                    return rows;
                }
                var workOwners = matchingWorks.Select(work => EF.Property<Guid>(work, "IntellectualPropertyId"));
                return rows.Where(property =>
                    propertyOwners.Contains(EF.Property<Guid>(property, VersionedColumns.Key))
                    || workOwners.Contains(EF.Property<Guid>(property, VersionedColumns.Key)));
            });
        if (!filters.Team.IsNone() || !filters.TeamId.IsNone())
        {
            var activeTeams = PublicTeams();
            var activeTeamIds = activeTeams
                .Select(item => EF.Property<Guid>(item, VersionedColumns.Key));
            var teams = context.FanSubTeams.Where(item =>
                activeTeamIds.Contains(EF.Property<Guid>(item, VersionedColumns.Key)));
            teams = filters.Team.Map(value => value.Trim().ToLowerInvariant()).Match(
                () => teams,
                team =>
                {
                    var currentMatchingTeamIds = activeTeams
                        .Where(item => item.FullName.ToLower().Contains(team) || item.ShortCode.ToLower().Contains(team))
                        .Select(item => EF.Property<Guid>(item, VersionedColumns.Key));
                    return teams.Where(item =>
                        currentMatchingTeamIds.Contains(EF.Property<Guid>(item, VersionedColumns.Key))
                        || item.FullName.ToLower().Contains(team) || item.ShortCode.ToLower().Contains(team));
                });
            teams = filters.TeamId.Match(() => teams,
                teamId => teams.Where(item => EF.Property<Guid>(item, VersionedColumns.Key) == teamId));
            var memberships = InState(context.ReleaseTeamMemberships, DeletionState.Active)
                .Join(teams,
                    membership => new
                    {
                        Id = EF.Property<Guid>(membership, "TeamId"),
                        Version = EF.Property<long>(membership, "TeamVersion")
                    },
                    item => new
                    {
                        Id = EF.Property<Guid>(item, VersionedColumns.Key),
                        Version = EF.Property<long>(item, VersionedColumns.Version)
                    },
                    (membership, _) => membership);
            var activeReleaseIds = InState(context.Releases, DeletionState.Active)
                .Select(release => EF.Property<Guid>(release, VersionedColumns.Key));
            var releaseWorkIds = PublicReleaseRows()
                .Where(release => activeReleaseIds.Contains(release.Id))
                .Join(memberships,
                    release => new { release.Id, release.Version },
                    membership => new
                    {
                        Id = EF.Property<Guid>(membership, "ReleaseId"),
                        Version = EF.Property<long>(membership, "ReleaseVersion")
                    },
                    (release, _) => release.WorkId);
            matchingWorks = matchingWorks.Where(work =>
                releaseWorkIds.Contains(EF.Property<Guid>(work, VersionedColumns.Key)));
        }
        if (requiresWork)
        {
            var workOwners = matchingWorks.Select(work => EF.Property<Guid>(work, "IntellectualPropertyId"));
            rows = rows.Where(property => workOwners.Contains(EF.Property<Guid>(property, VersionedColumns.Key)));
        }
        return ListPublicProperties(rows, request.Flipper, cancellationToken);
    }

    public async Task<IReadOnlyList<PublicCatalogCardData>> ListPublicCatalogCardData(
        IReadOnlyCollection<Guid> propertyIds,
        CancellationToken cancellationToken = default,
        Option<Guid> teamId = default)
    {
        if (propertyIds.Count == 0)
        {
            return [];
        }

        var activeReleaseIds = InState(context.Releases, DeletionState.Active)
            .Select(release => EF.Property<Guid>(release, VersionedColumns.Key));
        var releases = FilterPublicReleasesByTeam(PublicReleaseRows(), teamId)
            .Where(release => propertyIds.Contains(release.IntellectualPropertyId)
                              && activeReleaseIds.Contains(release.Id));
        var languages = await releases
            .Select(release => new { release.IntellectualPropertyId, release.Locale })
            .Distinct().AsNoTracking().ToListAsync(cancellationToken);
        var memberships = InState(context.ReleaseTeamMemberships, DeletionState.Active);
        memberships = teamId.Match(
            () => memberships,
            selectedTeam => memberships.Where(membership => EF.Property<Guid>(membership, "TeamId") == selectedTeam));
        var teams = await memberships
            .Join(releases,
                membership => new { Id = EF.Property<Guid>(membership, "ReleaseId"), Version = EF.Property<long>(membership, "ReleaseVersion") },
                release => new { release.Id, release.Version },
                (membership, release) => new { Membership = membership, release.IntellectualPropertyId })
            .Join(context.FanSubTeams,
                row => new { Id = EF.Property<Guid>(row.Membership, "TeamId"), Version = EF.Property<long>(row.Membership, "TeamVersion") },
                team => new { Id = EF.Property<Guid>(team, VersionedColumns.Key), Version = EF.Property<long>(team, VersionedColumns.Version) },
                (row, _) => row)
            .Join(PublicTeams(),
                row => EF.Property<Guid>(row.Membership, "TeamId"),
                team => EF.Property<Guid>(team, VersionedColumns.Key),
                (row, team) => new
                {
                    row.IntellectualPropertyId,
                    TeamId = EF.Property<Guid>(team, VersionedColumns.Key),
                    team.FullName,
                    team.ShortCode
                })
            .Distinct().AsNoTracking().ToListAsync(cancellationToken);
        return propertyIds.Select(id => new PublicCatalogCardData(
            id,
            languages.Where(language => language.IntellectualPropertyId == id)
                .Select(language => language.Locale).OrderBy(locale => locale, StringComparer.Ordinal).ToArray(),
            teams.Where(team => team.IntellectualPropertyId == id)
                .Select(team => new PublicWorkTeam(team.TeamId, team.FullName, team.ShortCode))
                .OrderBy(team => team.Name, StringComparer.OrdinalIgnoreCase).ThenBy(team => team.Id).ToArray()))
            .ToArray();
    }

    public Task<PagedResult<IntellectualPropertyListing>> ListPublicHeaderIntellectualProperties(
        ListRequest request,
        CancellationToken cancellationToken = default)
    {
        var rows = PublicIntellectualProperties()
            .Where(property => EF.Property<Guid?>(
                property,
                IntellectualPropertyConfiguration.HeaderImageIdProperty).HasValue);
        return ListPublicProperties(rows, request.Flipper, cancellationToken);
    }

    private static async Task<PagedResult<IntellectualPropertyListing>> ListPublicProperties(
        IQueryable<IntellectualProperty> rows,
        Flipper page,
        CancellationToken cancellationToken)
    {
        var total = await rows.LongCountAsync(cancellationToken);
        if ((long)(page.Index - 1) * page.Size > int.MaxValue)
        {
            return page.ToPage<IntellectualPropertyListing>(total, []);
        }
        var results = await page.Apply(
                rows.OrderBy(property => property.Name.ToLower())
                    .ThenBy(property => EF.Property<Guid>(property, VersionedColumns.Key))
                    .Select(property => new IntellectualPropertyListing(
                        EF.Property<Guid>(property, VersionedColumns.Key),
                        EF.Property<long>(property, VersionedColumns.Version),
                        property.Name,
                        property.Description,
                        EF.Property<Guid?>(property, IntellectualPropertyConfiguration.HeaderImageIdProperty),
                        false,
                        EF.Property<Guid?>(property, IntellectualPropertyConfiguration.CoverImageIdProperty))))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return page.ToPage(total, results);
    }

    public async Task<Option<WorkListing>> FindWork(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var row = await InState(context.Works, DeletionState.Active)
            .OfKey(id)
            .Join(
                InState(context.IntellectualProperties, DeletionState.Active),
                work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (work, property) => new WorkListing(
                    EF.Property<Guid>(work, VersionedColumns.Key),
                    EF.Property<long>(work, VersionedColumns.Version),
                    EF.Property<Guid>(work, "IntellectualPropertyId"),
                    property.Name,
                    work.Name,
                    work.Description,
                    work.Kind,
                    false,
                    EF.Property<Guid?>(work, IntellectualPropertyConfiguration.CoverImageIdProperty),
                    work.Status,
                    work.TranslationProgress))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? None : Some(row);
    }

    public async Task<Option<WorkUnitListing>> FindWorkUnit(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var row = await InState(context.WorkUnits, DeletionState.Active)
            .OfKey(id)
            .Join(
                InState(context.Works, DeletionState.Active),
                unit => EF.Property<Guid>(unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (unit, work) => new
                {
                    Unit = unit,
                    Work = work,
                    WorkId = EF.Property<Guid>(unit, "WorkId")
                })
            .Join(
                InState(context.IntellectualProperties, DeletionState.Active),
                row => EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (row, property) => new WorkUnitListing(
                    EF.Property<Guid>(row.Unit, VersionedColumns.Key),
                    EF.Property<long>(row.Unit, VersionedColumns.Version),
                    row.WorkId,
                    row.Work.Name,
                    row.Unit.Name,
                    row.Unit.Position,
                    false,
                    InState(context.WorkGroups, DeletionState.Active)
                        .Where(group => EF.Property<Guid>(group, VersionedColumns.Key)
                                        == EF.Property<Guid?>(row.Unit, "WorkGroupId")
                                        && EF.Property<Guid>(group, "WorkId") == row.WorkId
                                        && (row.Work.Kind == WorkKind.Manga || row.Work.Kind == WorkKind.AnimeSeries || row.Work.Kind == WorkKind.LightNovel || row.Work.Kind == WorkKind.VisualNovel))
                        .Select(group => (Guid?)EF.Property<Guid>(group, VersionedColumns.Key)).FirstOrDefault(),
                    InState(context.WorkGroups, DeletionState.Active)
                        .Where(group => EF.Property<Guid>(group, VersionedColumns.Key)
                                        == EF.Property<Guid?>(row.Unit, "WorkGroupId")
                                        && EF.Property<Guid>(group, "WorkId") == row.WorkId
                                        && (row.Work.Kind == WorkKind.Manga || row.Work.Kind == WorkKind.AnimeSeries || row.Work.Kind == WorkKind.LightNovel || row.Work.Kind == WorkKind.VisualNovel))
                        .Select(group => group.Name).FirstOrDefault(),
                    row.Unit.IsFiller,
                    EF.Property<Guid?>(row.Unit, IntellectualPropertyConfiguration.CoverImageIdProperty)))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? None : Some(row);
    }

    private IQueryable<WorkGroupListing> WorkGroupListings(IQueryable<WorkGroup> groups) =>
        groups
            .Join(InState(context.Works, DeletionState.Active)
                    .Where(work => work.Kind == WorkKind.Manga || work.Kind == WorkKind.AnimeSeries || work.Kind == WorkKind.LightNovel || work.Kind == WorkKind.VisualNovel),
                group => EF.Property<Guid>(group, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (group, work) => new { Group = group, Work = work })
            .Join(InState(context.IntellectualProperties, DeletionState.Active),
                row => EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (row, property) => new WorkGroupListing(
                    EF.Property<Guid>(row.Group, VersionedColumns.Key),
                    EF.Property<long>(row.Group, VersionedColumns.Version),
                    EF.Property<Guid>(row.Group, "WorkId"),
                    row.Work.Kind, row.Group.Name, row.Group.Position, EF.Property<int?>(row.Group, "TotalUnits"),
                    EF.Property<Guid?>(row.Group, IntellectualPropertyConfiguration.CoverImageIdProperty)));

    public async Task<Option<WorkGroupListing>> FindWorkGroup(
        Guid id, CancellationToken cancellationToken = default)
    {
        var groups = InState(context.WorkGroups, DeletionState.Active).OfKey(id);
        var row = await WorkGroupListings(groups)
            .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return row is null ? None : Some(row);
    }

    public async Task<PagedResult<WorkGroupListing>> ListWorkGroups(
        Guid workId,
        ListRequest request,
        CancellationToken cancellationToken = default,
        Option<bool> isFiller = default,
        DeletionState state = DeletionState.Active,
        bool includeLifecycleTokens = false)
    {
        await using var transaction = includeLifecycleTokens
            ? await DatabaseTransactions.BeginSerializable(context, cancellationToken)
            : null;
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var owner = (await FindWork(workId, cancellationToken)).ToNullable();
        if (owner is null || owner.Kind is not (WorkKind.Manga or WorkKind.AnimeSeries or WorkKind.LightNovel or WorkKind.VisualNovel))
        {
            return request.Flipper.ToPage<WorkGroupListing>(0, []);
        }
        var rows = InState(context.WorkGroups, state)
            .Where(group => EF.Property<Guid>(group, "WorkId") == workId);
        var term = request.Search.Map(value => value.Trim().ToLowerInvariant());
        rows = term.Match(() => rows, value => string.IsNullOrEmpty(value)
            ? rows : rows.Where(group => group.Name.ToLower().Contains(value)));
        var units = InState(context.WorkUnits, DeletionState.Active)
            .Where(unit => EF.Property<Guid>(unit, "WorkId") == workId);
        rows = isFiller.Match(() => rows, value => owner.Kind == WorkKind.AnimeSeries
            ? rows.Where(group => units.Any(unit => EF.Property<Guid?>(unit, "WorkGroupId")
                    == EF.Property<Guid>(group, VersionedColumns.Key) && unit.IsFiller == value))
            : rows.Where(group => false));
        var total = await rows.LongCountAsync(cancellationToken);
        var ordered = rows.OrderBy(group => group.Position)
            .ThenBy(group => EF.Property<Guid>(group, VersionedColumns.Key));
        var groups = await request.Flipper.Apply(ordered.Select(group => new WorkGroupListing(
                EF.Property<Guid>(group, VersionedColumns.Key),
                EF.Property<long>(group, VersionedColumns.Version),
                workId, owner.Kind, group.Name, group.Position, EF.Property<int?>(group, "TotalUnits"),
                EF.Property<Guid?>(group, IntellectualPropertyConfiguration.CoverImageIdProperty),
                owner.Kind == WorkKind.AnimeSeries && units.Any(unit =>
                    EF.Property<Guid?>(unit, "WorkGroupId") == EF.Property<Guid>(group, VersionedColumns.Key) && unit.IsFiller),
                owner.Kind == WorkKind.AnimeSeries && units.Any(unit =>
                    EF.Property<Guid?>(unit, "WorkGroupId") == EF.Property<Guid>(group, VersionedColumns.Key) && !unit.IsFiller),
                state == DeletionState.Deleted,
                LifecycleToken: 0)))
            .AsNoTracking().ToListAsync(cancellationToken);
        if (includeLifecycleTokens)
        {
            var lifecycleTokens = await context.LifecycleTokensAsync(
                nameof(WorkGroup),
                groups.Select(row => LifecycleEntityKey(row.Id, row.Version)).ToArray(),
                cancellationToken);
            groups = groups.Select(row => row with
            {
                LifecycleToken = lifecycleTokens[LifecycleEntityKey(row.Id, row.Version)]
            }).ToList();
            await transaction!.CommitAsync(cancellationToken);
        }
        return request.Flipper.ToPage(total, groups);
    }

    public async Task<Option<WorkRelationshipListing>> FindWorkRelationship(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var row = await InState(context.WorkRelationships, DeletionState.Active)
            .OfKey(id)
            .Join(
                InState(context.Works, DeletionState.Active),
                relationship => EF.Property<Guid>(relationship, "SourceWorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (relationship, source) => new { Relationship = relationship, Source = source })
            .Join(
                InState(context.Works, DeletionState.Active),
                row => EF.Property<Guid>(row.Relationship, "TargetWorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (row, target) => new WorkRelationshipListing(
                    EF.Property<Guid>(row.Relationship, VersionedColumns.Key),
                    EF.Property<long>(row.Relationship, VersionedColumns.Version),
                    EF.Property<Guid>(row.Relationship, "SourceWorkId"),
                    row.Source.Name,
                    EF.Property<Guid>(row.Relationship, "TargetWorkId"),
                    target.Name,
                    row.Relationship.Kind,
                    false))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? None : Some(row);
    }

    public async Task<Option<CatalogAliasListing>> FindCatalogAlias(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var row = await InState(context.CatalogAliases, DeletionState.Active)
            .OfKey(id)
            .Select(alias => new
            {
                Id = EF.Property<Guid>(alias, VersionedColumns.Key),
                Version = EF.Property<long>(alias, VersionedColumns.Version),
                OwnerId = EF.Property<Guid>(alias, "OwnerId"),
                OwnerScope = EF.Property<string>(alias, "OwnerScope"),
                alias.Name
            })
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return None;
        }

        var scope = Enum.Parse<CatalogAliasOwnerScope>(row.OwnerScope);
        if (!await IsVisibleAliasOwner(scope, row.OwnerId, cancellationToken))
        {
            return None;
        }

        return Some(new CatalogAliasListing(
            row.Id,
            row.Version,
            row.OwnerId,
            scope,
            row.Name,
            false));
    }

    public async Task<Option<ReleaseListing>> FindRelease(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var row = await InState(context.Releases, DeletionState.Active)
            .OfKey(id)
            .Where(release => release.Status != ReleaseStatus.Discarded)
            .Join(
                InState(context.WorkUnits, DeletionState.Active),
                release => EF.Property<Guid>(release, "WorkUnitId"),
                unit => EF.Property<Guid>(unit, VersionedColumns.Key),
                (release, unit) => new { Release = release, Unit = unit })
            .Join(
                InState(context.Works, DeletionState.Active),
                row => EF.Property<Guid>(row.Unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (row, work) => new { row.Release, row.Unit, Work = work })
            .Join(
                InState(context.IntellectualProperties, DeletionState.Active),
                row => EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (row, property) => new ReleaseListing(
                    EF.Property<Guid>(row.Release, VersionedColumns.Key),
                    EF.Property<long>(row.Release, VersionedColumns.Version),
                    EF.Property<Guid>(row.Release, "WorkUnitId"),
                    row.Unit.Name,
                    EF.Property<Guid>(row.Unit, "WorkId"),
                    row.Work.Name,
                    EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                    property.Name,
                    row.Release.Locale,
                    row.Release.Status == ReleaseStatus.Reverted ? ReleaseStatus.Published : row.Release.Status,
                    row.Release.Description,
                    false,
                    row.Work.Kind))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? None : Some(row);
    }

    public async Task<IReadOnlyList<ReleaseListing>> ResolvePublicReleases(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        return await ToReleaseListings(PublicReleaseRows()
                .Where(release => ids.Contains(release.Id)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ReleaseListing>> SearchPublicReleases(
        string query,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var term = query.Trim().ToLowerInvariant();
        if (term.Length == 0)
        {
            return [];
        }

        var matches = PublicReleaseRows()
            .Where(release => release.IntellectualPropertyName.ToLower().Contains(term)
                || release.WorkName.ToLower().Contains(term)
                || release.WorkUnitName.ToLower().Contains(term)
                || release.Locale.ToLower().Contains(term))
            .OrderBy(release => release.IntellectualPropertyName.ToLower())
            .ThenBy(release => release.WorkName.ToLower())
            .ThenBy(release => release.WorkUnitName.ToLower())
            .ThenBy(release => release.Locale)
            .ThenBy(release => release.Id)
            .Take(Math.Clamp(limit, 1, 50));
        return await ToReleaseListings(matches)
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    public async Task<PagedResult<ReleaseListing>> ListPublicReleases(
        Guid intellectualPropertyId,
        Flipper page,
        CancellationToken cancellationToken = default,
        Option<Guid> teamId = default)
    {
        var rows = FilterPublicReleasesByTeam(PublicReleaseRows(), teamId)
            .Where(row => row.IntellectualPropertyId == intellectualPropertyId);
        var total = await rows.LongCountAsync(cancellationToken);
        if ((long)(page.Index - 1) * page.Size > int.MaxValue)
        {
            return page.ToPage<ReleaseListing>(total, []);
        }

        var ordered = rows.OrderBy(row => row.WorkName.ToLower())
            .ThenBy(row => row.WorkId)
            .ThenBy(row => row.WorkUnitName.ToLower())
            .ThenBy(row => row.WorkUnitId)
            .ThenBy(row => row.Locale)
            .ThenBy(row => row.Id);
        var results = await page.Apply(ToReleaseListings(ordered)).AsNoTracking().ToListAsync(cancellationToken);
        return page.ToPage(total, results);
    }

    public async Task<IReadOnlyList<LatestPublicReleaseListing>> ListLatestPublicReleases(
        IModuleCreationOrder ordering,
        int limit,
        CancellationToken cancellationToken = default)
    {
        var publicRows = PublicReleaseRows();
        var publishedReleases = context.Releases
            .Where(release => release.Status == ReleaseStatus.Published);
        var visibleReleases = InState(publishedReleases, DeletionState.Active)
            .Where(release => publicRows.Any(row =>
                row.Id == EF.Property<Guid>(release, VersionedColumns.Key)
                && row.Version == EF.Property<long>(release, VersionedColumns.Version)));
        var releaseIds = await ordering.NewestFirst(visibleReleases)
            .AsNoTracking()
            .Take(limit)
            .Select(release => EF.Property<Guid>(release, VersionedColumns.Key))
            .ToListAsync(cancellationToken);
        if (releaseIds.Count == 0)
        {
            return [];
        }

        var createdAt = await ordering.CreatedAtAsync<Release>(releaseIds, cancellationToken);
        var rows = await ToReleaseListings(publicRows.Where(row => releaseIds.Contains(row.Id)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var rowsById = rows.ToDictionary(row => row.Id);
        return releaseIds
            .Where(rowsById.ContainsKey)
            .Select(id =>
            {
                var row = rowsById[id];
                var creationTime = createdAt.TryGetValue(id, out var time) ? time : None;
                return new LatestPublicReleaseListing(
                    row.Id,
                    row.IntellectualPropertyName,
                    row.WorkName,
                    row.WorkUnitName,
                    row.Locale,
                    creationTime);
            })
            .ToArray();
    }

    public async Task<Option<PublishedReleaseArchiveListing>> FindPublishedReleaseArchive(
        Guid fileId,
        CancellationToken cancellationToken = default)
    {
        var row = await PublishedReleaseArchives(fileId, false)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? None : Some(row);
    }

    public async Task<Option<PublishedReleaseArchiveListing>> FindPublishedReleaseArchiveForRelease(
        Guid releaseId,
        CancellationToken cancellationToken = default)
    {
        var row = await PublishedReleaseArchives(releaseId, true)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? None : Some(row);
    }

    private IQueryable<PublishedReleaseArchiveListing> PublishedReleaseArchives(Guid id, bool byRelease)
    {
        var published = context.Releases.Where(release => release.Status == ReleaseStatus.Published);
        var latestPublished = context.InDeletionState(published, DeletionState.Active).LatestOf(published);
        var archives = InState(context.ReleaseArchiveRecords, DeletionState.Active);
        if (byRelease)
        {
            latestPublished = latestPublished.Where(release => EF.Property<Guid>(release, VersionedColumns.Key) == id);
        }
        else
        {
            archives = archives.Where(archive => archive.FileId == id);
        }
        return latestPublished
            .Join(
                archives,
                release => new
                {
                    Id = EF.Property<Guid>(release, VersionedColumns.Key),
                    Version = EF.Property<long>(release, VersionedColumns.Version)
                },
                archive => new
                {
                    Id = EF.Property<Guid>(archive, VersionedColumns.Key),
                    Version = EF.Property<long>(archive, VersionedColumns.Version)
                },
                (release, archive) => new { Release = release, Archive = archive })
            .Join(
                InState(context.WorkUnits, DeletionState.Active),
                row => EF.Property<Guid>(row.Release, "WorkUnitId"),
                unit => EF.Property<Guid>(unit, VersionedColumns.Key),
                (row, unit) => new { row.Release, row.Archive, Unit = unit })
            .Join(
                InState(context.Works, DeletionState.Active),
                row => EF.Property<Guid>(row.Unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (row, work) => new { row.Release, row.Archive, row.Unit, Work = work })
            .Join(
                InState(context.IntellectualProperties, DeletionState.Active),
                row => EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (row, _) => new PublishedReleaseArchiveListing(
                    EF.Property<Guid>(row.Release, VersionedColumns.Key),
                    EF.Property<long>(row.Release, VersionedColumns.Version),
                    EF.Property<Guid>(row.Unit, VersionedColumns.Key),
                    row.Archive.FileId));
    }

    public async Task<Option<FanSubTeamListing>> FindTeam(
        Guid id,
        CancellationToken cancellationToken = default) =>
        await FindTeam(InState(context.FanSubTeams, DeletionState.Active), id, cancellationToken);

    public async Task<Option<FanSubTeamListing>> FindPublicTeam(
        Guid id,
        CancellationToken cancellationToken = default) =>
        await FindTeam(PublicTeams(), id, cancellationToken);

    private static async Task<Option<FanSubTeamListing>> FindTeam(
        IQueryable<FanSubTeam> teams,
        Guid id,
        CancellationToken cancellationToken)
    {
        var row = await teams
            .OfKey(id)
            .Select(team => new FanSubTeamListing(
                EF.Property<Guid>(team, VersionedColumns.Key),
                EF.Property<long>(team, VersionedColumns.Version),
                team.FullName,
                team.ShortCode,
                team.Members,
                EF.Property<string?>(team, "WebsiteUrl").ToOption(),
                team.Description,
                EF.Property<Guid?>(team, "LogoId").ToOption(),
                false,
                0,
                team.MemberStatuses))
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? None : Some(row);
    }

    public async Task<PublicCatalogFilterChoices> ListPublicCatalogFilterChoices(
        CancellationToken cancellationToken = default)
    {
        var participatingTeamIds = PublicTeamReleaseRows().Select(row => row.TeamId);
        var teams = await PublicTeams()
            .Where(team => participatingTeamIds.Contains(EF.Property<Guid>(team, VersionedColumns.Key)))
            .OrderBy(team => team.FullName)
            .ThenBy(team => EF.Property<Guid>(team, VersionedColumns.Key))
            .Select(team => new PublicWorkTeam(EF.Property<Guid>(team, VersionedColumns.Key), team.FullName, team.ShortCode))
            .ToListAsync(cancellationToken);
        var propertyIds = PublicCatalogProperties().Select(property => EF.Property<Guid>(property, VersionedColumns.Key));
        var workIds = InState(context.Works, DeletionState.Active)
            .Where(work => propertyIds.Contains(EF.Property<Guid>(work, "IntellectualPropertyId")))
            .Select(work => EF.Property<Guid>(work, VersionedColumns.Key));
        var propertyGenreIds = InState(context.IntellectualPropertyGenres, DeletionState.Active)
            .Where(assignment => propertyIds.Contains(EF.Property<Guid>(assignment, "IntellectualPropertyId")))
            .Select(assignment => EF.Property<Guid>(assignment, "GenreId"));
        var workGenreIds = InState(context.WorkGenres, DeletionState.Active)
            .Where(assignment => workIds.Contains(EF.Property<Guid>(assignment, "WorkId")))
            .Select(assignment => EF.Property<Guid>(assignment, "GenreId"));
        var genreNames = await InState(context.Genres, DeletionState.Active)
            .Where(genre => propertyGenreIds.Contains(EF.Property<Guid>(genre, VersionedColumns.Key))
                            || workGenreIds.Contains(EF.Property<Guid>(genre, VersionedColumns.Key)))
            .Select(genre => genre.Name).Distinct().OrderBy(name => name).ToListAsync(cancellationToken);
        return new PublicCatalogFilterChoices(teams.Select(team => team.Name).Distinct().ToArray(), genreNames, teams);
    }

    public async Task<PagedResult<FanSubTeamListing>> ListPublicTeams(
        ListRequest request,
        Option<string> language = default,
        CancellationToken cancellationToken = default)
    {
        var page = request.Flipper;
        var rows = PublicTeams();
        rows = request.Search.Map(value => value.Trim().ToLowerInvariant()).Match(
            () => rows,
            value => rows.Where(team => team.FullName.ToLower().Contains(value)
                                       || team.ShortCode.ToLower().Contains(value)));
        rows = language.Map(value => value.Trim().ToLowerInvariant()).Match(
            () => rows,
            value =>
            {
                var teamIds = PublicTeamReleaseRows()
                    .Where(release => release.Locale.ToLower() == value
                        || (value.Length == 2 && release.Locale.ToLower().StartsWith(value + "-")))
                    .Select(release => release.TeamId);
                return rows.Where(team => teamIds.Contains(EF.Property<Guid>(team, VersionedColumns.Key)));
            });
        var total = await rows.LongCountAsync(cancellationToken);
        if ((long)(page.Index - 1) * page.Size > int.MaxValue)
        {
            return page.ToPage<FanSubTeamListing>(total, []);
        }
        var results = await page.Apply(
                rows.OrderBy(team => team.FullName.ToLower())
                    .ThenBy(team => EF.Property<Guid>(team, VersionedColumns.Key))
                    .Select(team => new FanSubTeamListing(
                        EF.Property<Guid>(team, VersionedColumns.Key),
                        EF.Property<long>(team, VersionedColumns.Version),
                        team.FullName,
                        team.ShortCode,
                        team.Members,
                        EF.Property<string?>(team, "WebsiteUrl").ToOption(),
                        team.Description,
                        EF.Property<Guid?>(team, "LogoId").ToOption(),
                        false,
                        0,
                        team.MemberStatuses)))
            .AsNoTracking().ToListAsync(cancellationToken);
        return page.ToPage(total, results);
    }

    public async Task<IReadOnlyList<PublicTeamStatistics>> ListPublicTeamStatistics(
        IReadOnlyCollection<Guid> teamIds,
        CancellationToken cancellationToken = default)
    {
        if (teamIds.Count == 0)
        {
            return [];
        }
        var releases = PublicTeamReleaseRows().Where(row => teamIds.Contains(row.TeamId));
        var counts = await releases.GroupBy(row => row.TeamId)
            .Select(group => new
            {
                TeamId = group.Key,
                ReleaseCount = group.Select(row => row.ReleaseId).Distinct().Count(),
                WorkCount = group.Select(row => row.WorkId).Distinct().Count()
            }).ToListAsync(cancellationToken);
        var languages = await releases.Select(row => new { row.TeamId, row.Locale })
            .Distinct().ToListAsync(cancellationToken);
        var byTeam = counts.ToDictionary(row => row.TeamId);
        return teamIds.Select(id => new PublicTeamStatistics(
            id,
            byTeam.TryGetValue(id, out var count) ? count.ReleaseCount : 0,
            byTeam.TryGetValue(id, out count) ? count.WorkCount : 0,
            languages.Where(row => row.TeamId == id).Select(row => row.Locale)
                .OrderBy(locale => locale, StringComparer.Ordinal).ToArray())).ToArray();
    }

    private IQueryable<PublicTeamReleaseRow> PublicTeamReleaseRows()
    {
        var activeReleaseIds = InState(context.Releases, DeletionState.Active)
            .Select(release => EF.Property<Guid>(release, VersionedColumns.Key));
        return InState(context.ReleaseTeamMemberships, DeletionState.Active)
            .Join(PublicReleaseRows().Where(release => activeReleaseIds.Contains(release.Id)),
                membership => new { Id = EF.Property<Guid>(membership, "ReleaseId"), Version = EF.Property<long>(membership, "ReleaseVersion") },
                release => new { release.Id, release.Version },
                (membership, release) => new { Membership = membership, Release = release })
            .Join(context.FanSubTeams,
                row => new { Id = EF.Property<Guid>(row.Membership, "TeamId"), Version = EF.Property<long>(row.Membership, "TeamVersion") },
                team => new { Id = EF.Property<Guid>(team, VersionedColumns.Key), Version = EF.Property<long>(team, VersionedColumns.Version) },
                (row, _) => row)
            .Join(PublicTeams(),
                row => EF.Property<Guid>(row.Membership, "TeamId"),
                team => EF.Property<Guid>(team, VersionedColumns.Key),
                (row, team) => new PublicTeamReleaseRow
                {
                    TeamId = EF.Property<Guid>(team, VersionedColumns.Key),
                    ReleaseId = row.Release.Id,
                    ReleaseVersion = row.Release.Version,
                    WorkId = row.Release.WorkId,
                    Locale = row.Release.Locale
                });
    }

    private sealed class PublicTeamReleaseRow
    {
        public Guid TeamId { get; init; }
        public Guid ReleaseId { get; init; }
        public long ReleaseVersion { get; init; }
        public Guid WorkId { get; init; }
        public string Locale { get; init; } = string.Empty;
    }

    private IQueryable<FanSubPublicReleaseRow> FilterPublicReleasesByTeam(
        IQueryable<FanSubPublicReleaseRow> releases,
        Option<Guid> teamId) =>
        teamId.Match(
            () => releases,
            selectedTeam =>
            {
                var teamReleases = PublicTeamReleaseRows().Where(row => row.TeamId == selectedTeam);
                return releases.Where(release => teamReleases.Any(row =>
                    row.ReleaseId == release.Id && row.ReleaseVersion == release.Version));
            });

    internal IQueryable<FanSubTeam> PublicTeams()
    {
        var registrations = InState(context.FanSubTeamRegistrationRequests, DeletionState.Active);
        return InState(context.FanSubTeams, DeletionState.Active)
            .Where(team => !registrations.Any(request =>
                               EF.Property<Guid>(request, "TeamId") == EF.Property<Guid>(team, VersionedColumns.Key))
                           || registrations.Any(request =>
                               EF.Property<Guid>(request, "TeamId") == EF.Property<Guid>(team, VersionedColumns.Key)
                               && EF.Property<long>(request, "TeamVersion") == EF.Property<long>(team, VersionedColumns.Version)
                               && request.Status == FanSubTeamRegistrationStatus.Approved));
    }

    public async Task<PagedResult<FanSubTeamListing>> ListTeams(
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false)
    {
        await using var transaction = includeLifecycleTokens
            ? await DatabaseTransactions.BeginSerializable(context, cancellationToken)
            : null;
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var page = request.Flipper;
        var rows = InState(context.FanSubTeams, state);
        var term = request.Search.Map(value => value.Trim().ToLowerInvariant());
        rows = term.Match(
            () => rows,
            value => string.IsNullOrEmpty(value)
                ? rows
                : rows.Where(team => team.FullName.ToLower().Contains(value)
                                     || team.ShortCode.ToLower().Contains(value)));
        var total = await rows.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                rows.OrderBy(team => team.ShortCode.ToLower())
                    .ThenBy(team => EF.Property<Guid>(team, VersionedColumns.Key))
                    .Select(team => new FanSubTeamListing(
                        EF.Property<Guid>(team, VersionedColumns.Key),
                        EF.Property<long>(team, VersionedColumns.Version),
                        team.FullName,
                        team.ShortCode,
                        team.Members,
                        EF.Property<string?>(team, "WebsiteUrl").ToOption(),
                        team.Description,
                        EF.Property<Guid?>(team, "LogoId").ToOption(),
                        state == DeletionState.Deleted,
                        0,
                        team.MemberStatuses)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (includeLifecycleTokens)
        {
            var lifecycleTokens = await context.LifecycleTokensAsync(
                nameof(FanSubTeam),
                results.Select(row => LifecycleEntityKey(row.Id, row.Version)).ToArray(),
                cancellationToken);
            results = results.Select(row => row with
            {
                LifecycleToken = lifecycleTokens[LifecycleEntityKey(row.Id, row.Version)]
            }).ToList();
            await transaction!.CommitAsync(cancellationToken);
        }
        return page.ToPage(total, results);
    }

    public async Task<PagedResult<ReleaseListing>> ListReleases(
        ListRequest request,
        Option<Guid> workUnitId = default,
        Option<string> locale = default,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false)
    {
        await using var transaction = includeLifecycleTokens
            ? await DatabaseTransactions.BeginSerializable(context, cancellationToken)
            : null;
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var page = request.Flipper;
        var rows = InState(context.Releases, state)
            .Where(release => release.Status != ReleaseStatus.Discarded);
        rows = workUnitId.Match(
            () => rows,
            unitId => rows.Where(release => EF.Property<Guid>(release, "WorkUnitId") == unitId));
        var normalizedLocale = locale.Map(value => value.Trim());
        rows = normalizedLocale.Match(
            () => rows,
            value => string.IsNullOrWhiteSpace(value)
                ? rows
                : rows.Where(release => release.Locale == value));

        var units = InState(context.WorkUnits, DeletionState.Active);
        var works = InState(context.Works, DeletionState.Active);
        var properties = InState(context.IntellectualProperties, DeletionState.Active);
        var matching = rows
            .Join(units,
                release => EF.Property<Guid>(release, "WorkUnitId"),
                unit => EF.Property<Guid>(unit, VersionedColumns.Key),
                (release, unit) => new { Release = release, Unit = unit })
            .Join(works,
                row => EF.Property<Guid>(row.Unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (row, work) => new { row.Release, row.Unit, Work = work })
            .Join(properties,
                row => EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (row, property) => new { row.Release, row.Unit, row.Work, Property = property });

        var total = await matching.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                matching.OrderBy(row => row.Property.Name)
                    .ThenBy(row => row.Work.Name)
                    .ThenBy(row => row.Unit.Position)
                    .ThenBy(row => row.Release.Locale)
                    .ThenBy(row => EF.Property<Guid>(row.Release, VersionedColumns.Key))
                    .Select(row => new ReleaseListing(
                        EF.Property<Guid>(row.Release, VersionedColumns.Key),
                        EF.Property<long>(row.Release, VersionedColumns.Version),
                        EF.Property<Guid>(row.Release, "WorkUnitId"),
                        row.Unit.Name,
                        EF.Property<Guid>(row.Unit, "WorkId"),
                        row.Work.Name,
                        EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                        row.Property.Name,
                        row.Release.Locale,
                        row.Release.Status == ReleaseStatus.Reverted ? ReleaseStatus.Published : row.Release.Status,
                        row.Release.Description,
                        state == DeletionState.Deleted,
                        row.Work.Kind,
                        LifecycleToken: 0)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (includeLifecycleTokens)
        {
            var lifecycleTokens = await context.LifecycleTokensAsync(
                nameof(Release),
                results.Select(row => LifecycleEntityKey(row.Id, row.Version)).ToArray(),
                cancellationToken);
            results = results.Select(row => row with
            {
                LifecycleToken = lifecycleTokens[LifecycleEntityKey(row.Id, row.Version)]
            }).ToList();
            await transaction!.CommitAsync(cancellationToken);
        }
        return page.ToPage(total, results);
    }

    public async Task<PagedResult<ReleaseChecklistItemListing>> ListReleaseChecklistItems(
        Guid releaseId,
        long releaseVersion,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        Option<bool> completed = default)
    {
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var page = request.Flipper;
        if (!await HasVisibleReleaseVersion(releaseId, releaseVersion, cancellationToken))
        {
            return page.ToPage<ReleaseChecklistItemListing>(0, []);
        }

        var rows = InState(context.ReleaseChecklistItems, state)
            .Where(item => EF.Property<Guid>(item, "ReleaseId") == releaseId
                           && EF.Property<long>(item, "ReleaseVersion") == releaseVersion);
        rows = request.Search.Map(value => value.Trim().ToLowerInvariant()).Match(
            () => rows,
            value => string.IsNullOrEmpty(value) ? rows : rows.Where(item => item.Text.ToLower().Contains(value)));
        rows = completed.Match(() => rows, value => rows.Where(item => item.Completed == value));
        var total = await rows.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                rows.OrderBy(item => item.Locale)
                    .ThenBy(item => item.Text)
                    .ThenBy(item => EF.Property<Guid>(item, VersionedColumns.Key))
                    .Select(item => new ReleaseChecklistItemListing(
                        EF.Property<Guid>(item, VersionedColumns.Key),
                        EF.Property<long>(item, VersionedColumns.Version),
                        releaseId,
                        releaseVersion,
                        item.Text,
                        item.Locale,
                        item.Completed,
                        state == DeletionState.Deleted)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return page.ToPage(total, results);
    }

    public async Task<Option<ReleaseChecklistProgress>> GetReleaseChecklistProgress(
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken = default)
    {
        using var scope = context.SoftDelete.IncludeDeleted(false);
        if (!await HasVisibleReleaseVersion(releaseId, releaseVersion, cancellationToken))
        {
            return None;
        }

        var matching = InState(context.ReleaseChecklistItems, DeletionState.Active)
            .Where(item => EF.Property<Guid>(item, "ReleaseId") == releaseId
                           && EF.Property<long>(item, "ReleaseVersion") == releaseVersion);
        var total = await matching.CountAsync(cancellationToken);
        if (total == 0)
        {
            return None;
        }
        var completed = await matching.CountAsync(item => item.Completed, cancellationToken);
        return Some(new ReleaseChecklistProgress(
            total,
            completed,
            decimal.Divide(completed * 100m, total)));
    }

    public async Task<PagedResult<ReleaseCreditListing>> ListReleaseCredits(
        Guid releaseId,
        long releaseVersion,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        Option<ReleaseCreditScope> creditScope = default)
    {
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var page = request.Flipper;
        if (!await HasVisibleReleaseVersion(releaseId, releaseVersion, cancellationToken))
        {
            return page.ToPage<ReleaseCreditListing>(0, []);
        }

        var rows = InState(context.ReleaseCredits, state)
            .Where(credit => EF.Property<Guid>(credit, "ReleaseId") == releaseId
                             && EF.Property<long>(credit, "ReleaseVersion") == releaseVersion);
        rows = request.Search.Map(value => value.Trim().ToLowerInvariant()).Match(
            () => rows,
            value => string.IsNullOrEmpty(value) ? rows : rows.Where(credit =>
                credit.PersonName.ToLower().Contains(value) || credit.Position.ToLower().Contains(value)));
        rows = creditScope.Match(() => rows, value => rows.Where(credit => credit.Scope == value));
        var total = await rows.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                rows.OrderBy(credit => credit.Position)
                    .ThenBy(credit => credit.PersonName)
                    .ThenBy(credit => EF.Property<Guid>(credit, VersionedColumns.Key))
                    .Select(credit => new ReleaseCreditListing(
                        EF.Property<Guid>(credit, VersionedColumns.Key),
                        EF.Property<long>(credit, VersionedColumns.Version),
                        releaseId,
                        releaseVersion,
                        EF.Property<Guid>(credit, "OwnerId"),
                        credit.Scope,
                        credit.PersonName,
                        credit.Position,
                        state == DeletionState.Deleted,
                        EF.Property<Guid?>(credit, "AccountId"))))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return page.ToPage(total, results);
    }

    public async Task<PagedResult<ReleaseTeamMembershipListing>> ListReleaseTeamMemberships(
        Guid releaseId,
        long releaseVersion,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default)
    {
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var page = request.Flipper;
        if (!await HasVisibleReleaseVersion(releaseId, releaseVersion, cancellationToken))
        {
            return page.ToPage<ReleaseTeamMembershipListing>(0, []);
        }

        var rows = InState(context.ReleaseTeamMemberships, state)
            .Where(membership => EF.Property<Guid>(membership, "ReleaseId") == releaseId
                                 && EF.Property<long>(membership, "ReleaseVersion") == releaseVersion);
        var activeTeamIds = InState(context.FanSubTeams, DeletionState.Active)
            .Select(team => EF.Property<Guid>(team, VersionedColumns.Key));
        var matching = rows.Join(
            context.FanSubTeams.Where(team =>
                    activeTeamIds.Contains(EF.Property<Guid>(team, VersionedColumns.Key))),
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
            (membership, team) => new { Membership = membership, Team = team });
        matching = request.Search.Map(value => value.Trim().ToLowerInvariant()).Match(
            () => matching,
            value => string.IsNullOrEmpty(value) ? matching : matching.Where(row =>
                row.Team.FullName.ToLower().Contains(value) || row.Team.ShortCode.ToLower().Contains(value)));
        var total = await matching.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                matching.OrderBy(row => row.Team.ShortCode.ToLower())
                    .ThenBy(row => EF.Property<Guid>(row.Membership, VersionedColumns.Key))
                    .Select(row => new ReleaseTeamMembershipListing(
                        EF.Property<Guid>(row.Membership, VersionedColumns.Key),
                        EF.Property<long>(row.Membership, VersionedColumns.Version),
                        releaseId,
                        releaseVersion,
                        EF.Property<Guid>(row.Membership, "TeamId"),
                        EF.Property<long>(row.Membership, "TeamVersion"),
                        row.Team.FullName,
                        row.Team.ShortCode,
                        row.Team.Members,
                        EF.Property<string?>(row.Team, "WebsiteUrl").ToOption(),
                        row.Team.Description,
                        EF.Property<Guid?>(row.Team, "LogoId").ToOption(),
                        state == DeletionState.Deleted)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        return page.ToPage(total, results);
    }

    public async Task<PagedResult<IntellectualPropertyListing>> ListIntellectualProperties(
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false)
    {
        await using var transaction = includeLifecycleTokens
            ? await DatabaseTransactions.BeginSerializable(context, cancellationToken)
            : null;
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var page = request.Flipper;
        var rows = InState(context.IntellectualProperties, state);
        var term = request.Search.Map(value => value.Trim().ToLowerInvariant());
        rows = term.Match(
            () => rows,
            value => string.IsNullOrEmpty(value)
                ? rows
                : rows.Where(row => row.Name.ToLower().Contains(value)));
        rows = rows.InBucket(property => property.Name, request.Letter);
        var total = await rows.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                rows.OrderBy(row => row.Name.ToLower())
                    .ThenBy(row => EF.Property<Guid>(row, VersionedColumns.Key))
                    .Select(row => new IntellectualPropertyListing(
                        EF.Property<Guid>(row, VersionedColumns.Key),
                        EF.Property<long>(row, VersionedColumns.Version),
                        row.Name,
                        row.Description,
                        EF.Property<Guid?>(row, IntellectualPropertyConfiguration.HeaderImageIdProperty),
                        state == DeletionState.Deleted,
                        EF.Property<Guid?>(row, IntellectualPropertyConfiguration.CoverImageIdProperty))))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (includeLifecycleTokens)
        {
            var lifecycleTokens = await context.LifecycleTokensAsync(
                nameof(IntellectualProperty),
                results.Select(row => LifecycleEntityKey(row.Id, row.Version)).ToArray(),
                cancellationToken);
            results = results.Select(row => row with
            {
                LifecycleToken = lifecycleTokens[LifecycleEntityKey(row.Id, row.Version)]
            }).ToList();
        }
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return page.ToPage(total, results);
    }

    public async Task<PagedResult<WorkListing>> ListWorks(
        ListRequest request,
        Option<Guid> intellectualPropertyId = default,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false)
    {
        await using var transaction = includeLifecycleTokens
            ? await DatabaseTransactions.BeginSerializable(context, cancellationToken)
            : null;
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var page = request.Flipper;
        var rows = InState(context.Works, state);
        rows = intellectualPropertyId.Match(
            () => rows,
            ownerId => rows.Where(row => EF.Property<Guid>(row, "IntellectualPropertyId") == ownerId));
        var term = request.Search.Map(value => value.Trim().ToLowerInvariant());
        rows = term.Match(
            () => rows,
            value => string.IsNullOrEmpty(value)
                ? rows
                : rows.Where(row => row.Name.ToLower().Contains(value)));

        var matching = rows.Join(
            InState(context.IntellectualProperties, DeletionState.Active),
            work => EF.Property<Guid>(work, "IntellectualPropertyId"),
            property => EF.Property<Guid>(property, VersionedColumns.Key),
            (work, property) => new { Work = work, Property = property });
        var total = await matching.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                matching.OrderBy(row => row.Work.Name.ToLower())
                    .ThenBy(row => EF.Property<Guid>(row.Work, VersionedColumns.Key))
                    .Select(row => new WorkListing(
                        EF.Property<Guid>(row.Work, VersionedColumns.Key),
                        EF.Property<long>(row.Work, VersionedColumns.Version),
                        EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                        row.Property.Name,
                        row.Work.Name,
                        row.Work.Description,
                        row.Work.Kind,
                        state == DeletionState.Deleted,
                        EF.Property<Guid?>(row.Work, IntellectualPropertyConfiguration.CoverImageIdProperty),
                        row.Work.Status,
                        row.Work.TranslationProgress)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (includeLifecycleTokens)
        {
            var lifecycleTokens = await context.LifecycleTokensAsync(
                nameof(Work),
                results.Select(row => LifecycleEntityKey(row.Id, row.Version)).ToArray(),
                cancellationToken);
            results = results.Select(row => row with
            {
                LifecycleToken = lifecycleTokens[LifecycleEntityKey(row.Id, row.Version)]
            }).ToList();
        }
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return page.ToPage(total, results);
    }

    private static string LifecycleEntityKey(Guid id, long version) => $"{id}:{version}";

    public async Task<PagedResult<WorkUnitListing>> ListWorkUnits(
        Guid workId,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        Option<Guid> groupId = default,
        bool ungrouped = false,
        Option<bool> isFiller = default,
        bool includeLifecycleTokens = false)
    {
        await using var transaction = includeLifecycleTokens
            ? await DatabaseTransactions.BeginSerializable(context, cancellationToken)
            : null;
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var page = request.Flipper;
        var workVisible = await InState(context.Works, DeletionState.Active).OfKey(workId)
            .Join(InState(context.IntellectualProperties, DeletionState.Active),
                work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (work, property) => work).AnyAsync(cancellationToken);
        if (!workVisible)
        {
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            return page.ToPage<WorkUnitListing>(0, []);
        }
        var workName = await InState(context.Works, DeletionState.Active).OfKey(workId)
            .Select(row => row.Name).SingleAsync(cancellationToken);
        var workKind = await InState(context.Works, DeletionState.Active).OfKey(workId)
            .Select(row => row.Kind).SingleAsync(cancellationToken);
        var rows = InState(context.WorkUnits, state)
            .Where(row => EF.Property<Guid>(row, "WorkId") == workId);
        var term = request.Search.Map(value => value.Trim().ToLowerInvariant());
        rows = term.Match(() => rows, value => string.IsNullOrEmpty(value)
            ? rows : rows.Where(unit => unit.Name.ToLower().Contains(value)));
        rows = isFiller.Match(() => rows, value => workKind == WorkKind.AnimeSeries
            ? rows.Where(unit => unit.IsFiller == value) : rows.Where(unit => false));
        var supportsGroups = workKind == WorkKind.Manga || workKind == WorkKind.AnimeSeries
            || workKind == WorkKind.LightNovel || workKind == WorkKind.VisualNovel;
        var visibleGroups = InState(context.WorkGroups, DeletionState.Active)
            .Where(group => EF.Property<Guid>(group, "WorkId") == workId)
            .Select(group => (Guid?)EF.Property<Guid>(group, VersionedColumns.Key));
        if (!groupId.IsNone())
        {
            var selectedGroup = groupId.ToNullable();
            rows = supportsGroups
                ? rows.Where(unit => EF.Property<Guid?>(unit, "WorkGroupId") == selectedGroup
                    && visibleGroups.Contains(EF.Property<Guid?>(unit, "WorkGroupId")))
                : rows.Where(unit => false);
        }
        else if (ungrouped && supportsGroups)
        {
            rows = rows.Where(unit => EF.Property<Guid?>(unit, "WorkGroupId") == null
                || !visibleGroups.Contains(EF.Property<Guid?>(unit, "WorkGroupId")));
        }
        var total = await rows.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                rows.OrderBy(row => row.Position)
                    .ThenBy(row => EF.Property<Guid>(row, VersionedColumns.Key))
                    .Select(row => new WorkUnitListing(
                        EF.Property<Guid>(row, VersionedColumns.Key),
                        EF.Property<long>(row, VersionedColumns.Version),
                        workId,
                        workName,
                        row.Name,
                        row.Position,
                        state == DeletionState.Deleted,
                        InState(context.WorkGroups, DeletionState.Active)
                            .Where(group => EF.Property<Guid>(group, VersionedColumns.Key)
                                            == EF.Property<Guid?>(row, "WorkGroupId")
                                            && EF.Property<Guid>(group, "WorkId") == workId
                                            && (workKind == WorkKind.Manga || workKind == WorkKind.AnimeSeries || workKind == WorkKind.LightNovel || workKind == WorkKind.VisualNovel))
                            .Select(group => (Guid?)EF.Property<Guid>(group, VersionedColumns.Key)).FirstOrDefault(),
                        InState(context.WorkGroups, DeletionState.Active)
                            .Where(group => EF.Property<Guid>(group, VersionedColumns.Key)
                                            == EF.Property<Guid?>(row, "WorkGroupId")
                                            && EF.Property<Guid>(group, "WorkId") == workId
                                            && (workKind == WorkKind.Manga || workKind == WorkKind.AnimeSeries || workKind == WorkKind.LightNovel || workKind == WorkKind.VisualNovel))
                            .Select(group => group.Name).FirstOrDefault(),
                        row.IsFiller,
                        EF.Property<Guid?>(row, IntellectualPropertyConfiguration.CoverImageIdProperty),
                        LifecycleToken: 0)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (includeLifecycleTokens)
        {
            var lifecycleTokens = await context.LifecycleTokensAsync(
                nameof(WorkUnit),
                results.Select(row => LifecycleEntityKey(row.Id, row.Version)).ToArray(),
                cancellationToken);
            results = results.Select(row => row with
            {
                LifecycleToken = lifecycleTokens[LifecycleEntityKey(row.Id, row.Version)]
            }).ToList();
        }
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return page.ToPage(total, results);
    }

    public async Task<PagedResult<TranslationWorkUnitListing>> ListTranslationWorkUnits(
        ListRequest request,
        CancellationToken cancellationToken = default)
    {
        using var scope = context.SoftDelete.IncludeDeleted(false);
        var page = request.Flipper;
        var rows = InState(context.WorkUnits, DeletionState.Active)
            .Join(
                InState(context.Works, DeletionState.Active),
                unit => EF.Property<Guid>(unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (unit, work) => new { Unit = unit, Work = work })
            .Join(
                InState(context.IntellectualProperties, DeletionState.Active),
                row => EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (row, property) => new { row.Unit, row.Work, Property = property });
        var search = request.Search.GetOrElse(string.Empty).Trim();
        if (search.Length > 0)
        {
            if (search.Contains('\0') && context.Context.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
            {
                rows = rows.Where(row => false);
            }
            else
            {
                var pattern = TranslationWorkUnitSearchPattern(search);
                rows = rows.Where(row => Regex.IsMatch(row.Unit.Name, pattern)
                    || Regex.IsMatch(row.Work.Name, pattern)
                    || Regex.IsMatch(row.Property.Name, pattern));
            }
        }
        var total = await rows.LongCountAsync(cancellationToken);
        var ordered = rows.OrderBy(row => row.Property.Name.ToLower())
                    .ThenBy(row => row.Work.Name.ToLower())
                    .ThenBy(row => row.Unit.Position)
                    .ThenBy(row => EF.Property<Guid>(row.Unit, VersionedColumns.Key))
                    .Select(row => new TranslationWorkUnitListing(
                        EF.Property<Guid>(row.Unit, VersionedColumns.Key),
                        EF.Property<long>(row.Unit, VersionedColumns.Version),
                        EF.Property<Guid>(row.Work, VersionedColumns.Key),
                        row.Work.Name,
                        EF.Property<Guid>(row.Property, VersionedColumns.Key),
                        row.Property.Name,
                        row.Unit.Name,
                        row.Unit.Position))
            .AsNoTracking();
        var results = await page.Apply(ordered).ToListAsync(cancellationToken);
        return page.ToPage(total, results);
    }

    private static string TranslationWorkUnitSearchPattern(string search)
    {
        var pattern = new StringBuilder();
        foreach (var rune in search.EnumerateRunes())
        {
            var variants = CaseVariants.Value.TryGetValue(Rune.ToUpperInvariant(rune), out var group)
                ? group.Where(variant => string.Equals(
                    rune.ToString(), variant.ToString(), StringComparison.OrdinalIgnoreCase)).ToArray()
                : [rune];
            if (variants.Length == 1)
            {
                pattern.Append(Regex.Escape(rune.ToString()));
            }
            else
            {
                pattern.Append("(?:");
                pattern.AppendJoin('|', variants.Select(variant => Regex.Escape(variant.ToString())));
                pattern.Append(')');
            }
        }
        return pattern.ToString();
    }

    public async Task<PagedResult<WorkRelationshipListing>> ListWorkRelationships(
        Guid workId,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        Option<WorkRelationshipKind> kind = default,
        bool includeLifecycleTokens = false)
    {
        await using var transaction = includeLifecycleTokens
            ? await DatabaseTransactions.BeginSerializable(context, cancellationToken)
            : null;
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var page = request.Flipper;
        var visibleWorks = InState(context.Works, DeletionState.Active);
        if (!await visibleWorks.OfKey(workId).AnyAsync(cancellationToken))
        {
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            return page.ToPage<WorkRelationshipListing>(0, []);
        }
        var rows = InState(context.WorkRelationships, state).Where(row =>
            EF.Property<Guid>(row, "SourceWorkId") == workId
            || EF.Property<Guid>(row, "TargetWorkId") == workId);
        rows = kind.Match(
            () => rows,
            value => rows.Where(relationship => relationship.Kind == value));
        var matching = rows.Join(
            visibleWorks,
            relationship => EF.Property<Guid>(relationship, "SourceWorkId"),
            work => EF.Property<Guid>(work, VersionedColumns.Key),
            (relationship, source) => new { Relationship = relationship, Source = source })
            .Join(
                visibleWorks,
                row => EF.Property<Guid>(row.Relationship, "TargetWorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (row, target) => new { row.Relationship, row.Source, Target = target });
        var term = request.Search.Map(value => value.Trim().ToLowerInvariant());
        matching = term.Match(
            () => matching,
            value => string.IsNullOrEmpty(value) ? matching
                : matching.Where(row => row.Source.Name.ToLower().Contains(value)
                    || row.Target.Name.ToLower().Contains(value)));
        var total = await matching.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                matching.OrderBy(row => row.Source.Name)
                    .ThenBy(row => row.Target.Name)
                    .ThenBy(row => EF.Property<Guid>(row.Relationship, VersionedColumns.Key))
                    .Select(row => new WorkRelationshipListing(
                        EF.Property<Guid>(row.Relationship, VersionedColumns.Key),
                        EF.Property<long>(row.Relationship, VersionedColumns.Version),
                        EF.Property<Guid>(row.Relationship, "SourceWorkId"),
                        row.Source.Name,
                        EF.Property<Guid>(row.Relationship, "TargetWorkId"),
                        row.Target.Name,
                        row.Relationship.Kind,
                        state == DeletionState.Deleted,
                        LifecycleToken: 0)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        if (includeLifecycleTokens)
        {
            var lifecycleTokens = await context.LifecycleTokensAsync(
                nameof(WorkRelationship),
                results.Select(row => LifecycleEntityKey(row.Id, row.Version)).ToArray(),
                cancellationToken);
            results = results.Select(row => row with
            {
                LifecycleToken = lifecycleTokens[LifecycleEntityKey(row.Id, row.Version)]
            }).ToList();
            await transaction!.CommitAsync(cancellationToken);
        }
        return page.ToPage(total, results);
    }

    public async Task<PagedResult<CatalogAliasListing>> ListCatalogAliases(
        CatalogAliasOwnerScope ownerScope,
        Guid ownerId,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false)
    {
        if (!Enum.IsDefined(ownerScope))
        {
            throw new ArgumentOutOfRangeException(nameof(ownerScope));
        }

        await using var transaction = includeLifecycleTokens
            ? await DatabaseTransactions.BeginSerializable(context, cancellationToken)
            : null;
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var page = request.Flipper;
        if (!await IsVisibleAliasOwner(ownerScope, ownerId, cancellationToken))
        {
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            return page.ToPage<CatalogAliasListing>(0, []);
        }

        var aliases = InState(context.CatalogAliases, state)
            .Where(alias => EF.Property<Guid>(alias, "OwnerId") == ownerId
                            && EF.Property<string>(alias, "OwnerScope") == ownerScope.ToString());
        var term = request.Search.Map(value => value.Trim().ToLowerInvariant());
        aliases = term.Match(
            () => aliases,
            value => string.IsNullOrEmpty(value)
                ? aliases
                : aliases.Where(alias => alias.Name.ToLower().Contains(value)));

        var total = await aliases.LongCountAsync(cancellationToken);
        var results = await page.Apply(
                aliases.OrderBy(alias => alias.Name.ToLower())
                    .ThenBy(alias => EF.Property<Guid>(alias, VersionedColumns.Key))
                    .Select(alias => new CatalogAliasListing(
                        EF.Property<Guid>(alias, VersionedColumns.Key),
                        EF.Property<long>(alias, VersionedColumns.Version),
                        ownerId,
                        ownerScope,
                        alias.Name,
                        state == DeletionState.Deleted,
                        LifecycleToken: 0)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        if (includeLifecycleTokens)
        {
            var lifecycleTokens = await context.LifecycleTokensAsync(
                nameof(CatalogAlias),
                results.Select(row => LifecycleEntityKey(row.Id, row.Version)).ToArray(),
                cancellationToken);
            results = results.Select(row => row with
            {
                LifecycleToken = lifecycleTokens[LifecycleEntityKey(row.Id, row.Version)]
            }).ToList();
            await transaction!.CommitAsync(cancellationToken);
        }

        return page.ToPage(total, results);
    }

    private async Task<bool> IsVisibleAliasOwner(
        CatalogAliasOwnerScope ownerScope,
        Guid ownerId,
        CancellationToken cancellationToken) =>
        ownerScope switch
        {
            CatalogAliasOwnerScope.IntellectualProperty =>
                await InState(context.IntellectualProperties, DeletionState.Active)
                    .OfKey(ownerId)
                    .AnyAsync(cancellationToken),
            CatalogAliasOwnerScope.Work =>
                await InState(context.Works, DeletionState.Active)
                    .OfKey(ownerId)
                    .Join(
                        InState(context.IntellectualProperties, DeletionState.Active),
                        work => EF.Property<Guid>(work, "IntellectualPropertyId"),
                        property => EF.Property<Guid>(property, VersionedColumns.Key),
                        (work, _) => work)
                    .AnyAsync(cancellationToken),
            _ => false
        };

    private IQueryable<TEntity> InState<TEntity>(IQueryable<TEntity> rows, DeletionState state)
        where TEntity : class =>
        context.InDeletionState(rows, state).LatestOf(rows);

    private static IQueryable<ReleaseListing> ToReleaseListings(IQueryable<FanSubPublicReleaseRow> rows) =>
        rows.Select(row => new ReleaseListing(
            row.Id, row.Version, row.WorkUnitId, row.WorkUnitName, row.WorkId, row.WorkName,
            row.IntellectualPropertyId, row.IntellectualPropertyName, row.Locale, row.Status,
            row.Description, false, row.WorkKind));

    internal IQueryable<FanSubPublicReleaseRow> PublicReleaseRows()
    {
        var published = context.Releases.Where(release => release.Status == ReleaseStatus.Published);
        return InState(published, DeletionState.Active)
            .Join(
                InState(context.WorkUnits, DeletionState.Active),
                release => EF.Property<Guid>(release, "WorkUnitId"),
                unit => EF.Property<Guid>(unit, VersionedColumns.Key),
                (release, unit) => new { Release = release, Unit = unit })
            .Join(
                InState(context.Works, DeletionState.Active),
                row => EF.Property<Guid>(row.Unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (row, work) => new { row.Release, row.Unit, Work = work })
            .Join(
                InState(context.IntellectualProperties, DeletionState.Active),
                row => EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                property => EF.Property<Guid>(property, VersionedColumns.Key),
                (row, property) => new FanSubPublicReleaseRow
                {
                    Id = EF.Property<Guid>(row.Release, VersionedColumns.Key),
                    Version = EF.Property<long>(row.Release, VersionedColumns.Version),
                    WorkUnitId = EF.Property<Guid>(row.Release, "WorkUnitId"),
                    WorkUnitName = row.Unit.Name,
                    WorkId = EF.Property<Guid>(row.Unit, "WorkId"),
                    WorkName = row.Work.Name,
                    WorkKind = row.Work.Kind,
                    IntellectualPropertyId = EF.Property<Guid>(row.Work, "IntellectualPropertyId"),
                    IntellectualPropertyName = property.Name,
                    Locale = row.Release.Locale,
                    Status = row.Release.Status,
                    Description = row.Release.Description
                });
    }

    internal sealed class FanSubPublicReleaseRow
    {
        public Guid Id { get; init; }
        public long Version { get; init; }
        public Guid WorkUnitId { get; init; }
        public string WorkUnitName { get; init; } = string.Empty;
        public Guid WorkId { get; init; }
        public string WorkName { get; init; } = string.Empty;
        public WorkKind WorkKind { get; init; }
        public Guid IntellectualPropertyId { get; init; }
        public string IntellectualPropertyName { get; init; } = string.Empty;
        public string Locale { get; init; } = string.Empty;
        public ReleaseStatus Status { get; init; }
        public string Description { get; init; } = string.Empty;
    }

    private IQueryable<IntellectualProperty> PublicIntellectualProperties()
    {
        var units = InState(context.WorkUnits, DeletionState.Active);
        var works = InState(context.Works, DeletionState.Active);
        var publicPropertyIds = InState(
                context.Releases.Where(release => release.Status == ReleaseStatus.Published),
                DeletionState.Active)
            .Join(
                units,
                release => EF.Property<Guid>(release, "WorkUnitId"),
                unit => EF.Property<Guid>(unit, VersionedColumns.Key),
                (release, unit) => unit)
            .Join(
                works,
                unit => EF.Property<Guid>(unit, "WorkId"),
                work => EF.Property<Guid>(work, VersionedColumns.Key),
                (_, work) => EF.Property<Guid>(work, "IntellectualPropertyId"));

        return InState(context.IntellectualProperties, DeletionState.Active)
            .Where(property => publicPropertyIds.Contains(
                EF.Property<Guid>(property, VersionedColumns.Key)));
    }

    private IQueryable<IntellectualProperty> PublicCatalogProperties() =>
        InState(context.IntellectualProperties, DeletionState.Active);

    internal async Task<IReadOnlyList<IntellectualPropertyListing>> ListPublicFavouriteProperties(
        IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await PublicCatalogProperties()
            .OfKeys(ids)
            .Select(property => new IntellectualPropertyListing(
                EF.Property<Guid>(property, VersionedColumns.Key),
                EF.Property<long>(property, VersionedColumns.Version),
                property.Name,
                property.Description,
                EF.Property<Guid?>(property, IntellectualPropertyConfiguration.HeaderImageIdProperty),
                false,
                EF.Property<Guid?>(property, IntellectualPropertyConfiguration.CoverImageIdProperty)))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

    private Task<bool> HasVisibleReleaseVersion(
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken) =>
        InState(context.Releases, DeletionState.Active)
            .AnyAsync(
                release => EF.Property<Guid>(release, VersionedColumns.Key) == releaseId
                           && EF.Property<long>(release, VersionedColumns.Version) == releaseVersion,
                cancellationToken);
}
