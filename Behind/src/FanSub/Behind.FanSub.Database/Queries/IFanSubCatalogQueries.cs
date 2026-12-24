using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.Queries;

public interface IFanSubCatalogQueries
{
    Task<Option<IntellectualPropertyListing>> FindIntellectualProperty(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<Option<IntellectualPropertyListing>> FindPublicIntellectualProperty(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<Option<PublicIntellectualPropertyCatalogListing>> FindPublicIntellectualPropertyCatalog(
        Guid id,
        CancellationToken cancellationToken = default,
        Option<Guid> teamId = default);

    Task<IReadOnlyList<IntellectualPropertyListing>> ResolvePublicIntellectualProperties(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<IntellectualPropertyListing>> SearchPublicIntellectualProperties(
        string query,
        int limit,
        CancellationToken cancellationToken = default);

    Task<PagedResult<IntellectualPropertyListing>> ListPublicIntellectualProperties(
        ListRequest request,
        CancellationToken cancellationToken = default,
        PublicCatalogFilters filters = default);

    Task<IReadOnlyList<PublicCatalogCardData>> ListPublicCatalogCardData(
        IReadOnlyCollection<Guid> propertyIds,
        CancellationToken cancellationToken = default,
        Option<Guid> teamId = default);

    Task<PublicCatalogFilterChoices> ListPublicCatalogFilterChoices(
        CancellationToken cancellationToken = default);

    Task<PagedResult<IntellectualPropertyListing>> ListPublicHeaderIntellectualProperties(
        ListRequest request,
        CancellationToken cancellationToken = default);

    Task<Option<WorkListing>> FindWork(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<Option<WorkUnitListing>> FindWorkUnit(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<Option<WorkGroupListing>> FindWorkGroup(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<PagedResult<WorkGroupListing>> ListWorkGroups(
        Guid workId,
        ListRequest request,
        CancellationToken cancellationToken = default,
        Option<bool> isFiller = default,
        DeletionState state = DeletionState.Active,
        bool includeLifecycleTokens = false);

    Task<Option<WorkRelationshipListing>> FindWorkRelationship(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<Option<CatalogAliasListing>> FindCatalogAlias(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<Option<ReleaseListing>> FindRelease(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReleaseListing>> ResolvePublicReleases(
        IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ReleaseListing>> SearchPublicReleases(
        string query,
        int limit,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ReleaseListing>> ListPublicReleases(
        Guid intellectualPropertyId,
        Flipper page,
        CancellationToken cancellationToken = default,
        Option<Guid> teamId = default);

    Task<IReadOnlyList<LatestPublicReleaseListing>> ListLatestPublicReleases(
        IModuleCreationOrder ordering,
        int limit,
        CancellationToken cancellationToken = default);

    Task<Option<PublishedReleaseArchiveListing>> FindPublishedReleaseArchive(
        Guid fileId,
        CancellationToken cancellationToken = default);

    Task<Option<PublishedReleaseArchiveListing>> FindPublishedReleaseArchiveForRelease(
        Guid releaseId,
        CancellationToken cancellationToken = default);

    Task<Option<FanSubTeamListing>> FindTeam(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<Option<FanSubTeamListing>> FindPublicTeam(
        Guid id,
        CancellationToken cancellationToken = default);

    Task<PagedResult<FanSubTeamListing>> ListTeams(
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false);

    Task<PagedResult<FanSubTeamListing>> ListPublicTeams(
        ListRequest request,
        Option<string> language = default,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PublicTeamStatistics>> ListPublicTeamStatistics(
        IReadOnlyCollection<Guid> teamIds,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ReleaseListing>> ListReleases(
        ListRequest request,
        Option<Guid> workUnitId = default,
        Option<string> locale = default,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false);

    Task<PagedResult<ReleaseChecklistItemListing>> ListReleaseChecklistItems(
        Guid releaseId,
        long releaseVersion,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        Option<bool> completed = default);

    Task<Option<ReleaseChecklistProgress>> GetReleaseChecklistProgress(
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken = default);

    Task<PagedResult<ReleaseCreditListing>> ListReleaseCredits(
        Guid releaseId,
        long releaseVersion,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        Option<ReleaseCreditScope> creditScope = default);

    Task<PagedResult<ReleaseTeamMembershipListing>> ListReleaseTeamMemberships(
        Guid releaseId,
        long releaseVersion,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default);

    Task<PagedResult<IntellectualPropertyListing>> ListIntellectualProperties(
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false);

    Task<PagedResult<WorkListing>> ListWorks(
        ListRequest request,
        Option<Guid> intellectualPropertyId = default,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false);

    Task<PagedResult<WorkUnitListing>> ListWorkUnits(
        Guid workId,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        Option<Guid> groupId = default,
        bool ungrouped = false,
        Option<bool> isFiller = default,
        bool includeLifecycleTokens = false);

    Task<PagedResult<TranslationWorkUnitListing>> ListTranslationWorkUnits(
        ListRequest request,
        CancellationToken cancellationToken = default);

    Task<PagedResult<WorkRelationshipListing>> ListWorkRelationships(
        Guid workId,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        Option<WorkRelationshipKind> kind = default,
        bool includeLifecycleTokens = false);

    Task<PagedResult<CatalogAliasListing>> ListCatalogAliases(
        CatalogAliasOwnerScope ownerScope,
        Guid ownerId,
        ListRequest request,
        DeletionState state = DeletionState.Active,
        CancellationToken cancellationToken = default,
        bool includeLifecycleTokens = false);
}
