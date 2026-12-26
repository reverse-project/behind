using System.Collections.Immutable;
using Behind.Common;
using Behind.Common.Database;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.DataTransferObjects;

public sealed record GenreDraft(string Name);

public sealed record CatalogAliasDraft(
    Guid OwnerId,
    CatalogAliasOwnerScope OwnerScope,
    string Name);

public sealed record IntellectualPropertyDraft(
    string Name,
    string Description,
    Option<Guid> HeaderImageId = default,
    Option<Guid> CoverImageId = default);

public sealed record WorkDraft(
    string Name,
    string Description,
    WorkKind Kind,
    Guid IntellectualPropertyId,
    Option<Guid> CoverImageId = default,
    WorkStatus Status = WorkStatus.Active,
    ImmutableArray<WorkTranslationProgress> TranslationProgress = default);

public sealed record WorkGroupDraft(string Name, int Position, Guid WorkId, int? TotalUnits = null,
    Option<Guid> CoverImageId = default);

public sealed record WorkUnitDraft(
    string Name,
    int Position,
    Guid WorkId,
    Option<Option<Guid>> GroupId = default,
    Option<bool> IsFiller = default,
    Option<Option<Guid>> CoverImageId = default);

public sealed record WorkRelationshipDraft(
    Guid SourceWorkId,
    Guid TargetWorkId,
    WorkRelationshipKind Kind);

public sealed record ReleaseDraft(
    Guid WorkUnitId,
    string Locale,
    string Description);

public sealed record ReleasePageDraft(
    Guid ReleaseId,
    long ReleaseVersion,
    Guid ImageId,
    string FileName,
    int Position);

public sealed record ReleasePageOrderItem(Guid Id, long ExpectedVersion);

public sealed record ReleasePageImportFile(string FileName, byte[] Content);

public sealed record ReleasePageListing(
    Guid Id,
    long Version,
    Guid ReleaseId,
    long ReleaseVersion,
    Guid ImageId,
    string FileName,
    int Position,
    long LifecycleToken = 0);

public abstract record ReleasePageUploadResult
{
    public sealed record Saved(ReleasePageListing Page) : ReleasePageUploadResult;

    public sealed record Failed(VersionedSaveResult Result) : ReleasePageUploadResult;
}

public abstract record ReleasePageImportResult
{
    public sealed record Saved(IReadOnlyList<ReleasePageListing> Pages) : ReleasePageImportResult;

    public sealed record Failed(VersionedSaveResult Result) : ReleasePageImportResult;
}

public sealed record ReleaseChecklistItemDraft(
    Guid ReleaseId,
    long ReleaseVersion,
    string Text,
    string Locale,
    bool Completed);

public sealed record ReleaseCreditDraft(
    Guid ReleaseId,
    long ReleaseVersion,
    Guid OwnerId,
    string PersonName,
    string Position,
    ReleaseCreditScope Scope,
    Guid? AccountId = null);

public sealed record ReleaseTeamMembershipDraft(
    Guid ReleaseId,
    long ReleaseVersion,
    Guid TeamId,
    long TeamVersion);

public sealed record WorkTeamAssignmentDraft(Guid WorkId, Guid TeamId, long TeamVersion);

public sealed record FanSubTeamDraft(
    string FullName,
    string ShortCode,
    ImmutableArray<string> Members,
    Option<string> WebsiteUrl,
    string Description,
    Option<Guid> LogoId,
    ImmutableArray<FanSubTeamMemberStatus>? MemberStatuses = null);

public sealed record IntellectualPropertyGenreDraft(Guid IntellectualPropertyId, Guid GenreId);

public sealed record WorkGenreDraft(Guid WorkId, Guid GenreId);

public sealed record GenreListing(Guid Id, long Version, string Name, bool IsDeleted, long LifecycleToken = 0);

public sealed record CatalogAliasListing(
    Guid Id,
    long Version,
    Guid OwnerId,
    CatalogAliasOwnerScope OwnerScope,
    string Name,
    bool IsDeleted,
    long LifecycleToken = 0);

public sealed record GenreAssignmentListing(
    Guid Id,
    long Version,
    Guid OwnerId,
    Guid GenreId,
    string GenreName,
    bool IsDeleted,
    long LifecycleToken = 0);

public sealed record IntellectualPropertyListing(
    Guid Id,
    long Version,
    string Name,
    string Description,
    Guid? HeaderImageId,
    bool IsDeleted,
    Guid? CoverImageId = null,
    long LifecycleToken = 0);

public sealed record PublicCatalogCardData(
    Guid IntellectualPropertyId,
    IReadOnlyList<string> Languages,
    IReadOnlyList<PublicWorkTeam> Teams);

public sealed record WorkListing(
    Guid Id,
    long Version,
    Guid IntellectualPropertyId,
    string IntellectualPropertyName,
    string Name,
    string Description,
    WorkKind Kind,
    bool IsDeleted,
    Guid? CoverImageId = null,
    WorkStatus Status = WorkStatus.Active,
    ImmutableArray<WorkTranslationProgress> TranslationProgress = default,
    long LifecycleToken = 0);

public sealed record WorkUnitListing(
    Guid Id,
    long Version,
    Guid WorkId,
    string WorkName,
    string Name,
    int Position,
    bool IsDeleted,
    Guid? GroupId = null,
    string? GroupName = null,
    bool IsFiller = false,
    Guid? CoverImageId = null,
    long LifecycleToken = 0);

public sealed record WorkGroupListing(
    Guid Id,
    long Version,
    Guid WorkId,
    WorkKind WorkKind,
    string Name,
    int Position,
    int? TotalUnits = null,
    Guid? CoverImageId = null,
    bool HasFiller = false,
    bool HasNonFiller = false,
    bool IsDeleted = false,
    long LifecycleToken = 0);

public sealed record PublicIntellectualPropertyCatalogListing(
    IntellectualPropertyListing IntellectualProperty,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Genres,
    IReadOnlyList<PublicCatalogWorkListing> Works);

public sealed record PublicCatalogWorkListing(
    string Name,
    string Description,
    WorkKind Kind,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Genres,
    IReadOnlyList<PublicCatalogWorkRelationshipListing> Relationships,
    IReadOnlyList<PublicCatalogWorkUnitListing> Units,
    IReadOnlyList<PublicCatalogWorkGroupListing> Groups,
    WorkStatus Status = WorkStatus.Active,
    ImmutableArray<WorkTranslationProgress> TranslationProgress = default,
    Guid Id = default,
    Guid? CoverImageId = null)
{
    public PublicCatalogWorkListing(
        string name,
        string description,
        WorkKind kind,
        IReadOnlyList<string> aliases,
        IReadOnlyList<string> genres,
        IReadOnlyList<PublicCatalogWorkRelationshipListing> relationships,
        IReadOnlyList<PublicCatalogWorkUnitListing> units)
        : this(name, description, kind, aliases, genres, relationships, units, [])
    {
    }
}

public sealed record PublicCatalogWorkGroupListing(Guid Id, string Name, int Position, int? TotalUnits = null,
    Guid? CoverImageId = null);

public sealed record PublicCatalogWorkRelationshipListing(
    Guid RelatedIntellectualPropertyId,
    string RelatedWorkName,
    WorkRelationshipKind Kind);

public sealed record PublicCatalogWorkUnitListing(
    Guid Id,
    string Name,
    int Position,
    IReadOnlyList<PublicCatalogReleaseListing> Releases,
    Guid? GroupId = null,
    bool IsFiller = false,
    Guid? CoverImageId = null);

public sealed record PublicCatalogReleaseListing(Guid WorkUnitId, Guid Id, string Locale);

public sealed record LatestPublicReleaseListing(
    Guid Id,
    string IntellectualPropertyName,
    string WorkName,
    string WorkUnitName,
    string Locale,
    Option<DateTimeOffset> CreatedAt);

public sealed record TranslationWorkUnitListing(
    Guid Id,
    long Version,
    Guid WorkId,
    string WorkName,
    Guid IntellectualPropertyId,
    string IntellectualPropertyName,
    string Name,
    int Position);

public sealed record WorkRelationshipListing(
    Guid Id,
    long Version,
    Guid SourceWorkId,
    string SourceWorkName,
    Guid TargetWorkId,
    string TargetWorkName,
    WorkRelationshipKind Kind,
    bool IsDeleted,
    long LifecycleToken = 0);

public sealed record ReleaseListing(
    Guid Id,
    long Version,
    Guid WorkUnitId,
    string WorkUnitName,
    Guid WorkId,
    string WorkName,
    Guid IntellectualPropertyId,
    string IntellectualPropertyName,
    string Locale,
    ReleaseStatus Status,
    string Description,
    bool IsDeleted,
    WorkKind? WorkKind = null,
    long LifecycleToken = 0);

public sealed record PublishedReleasePageSet(
    ReleaseListing Release,
    IReadOnlyList<ReleasePageListing> Pages);

public sealed record PublishedReleaseArchiveListing(
    Guid ReleaseId,
    long ReleaseVersion,
    Guid WorkUnitId,
    Guid FileId);

public sealed record ReleaseChecklistItemListing(
    Guid Id,
    long Version,
    Guid ReleaseId,
    long ReleaseVersion,
    string Text,
    string Locale,
    bool Completed,
    bool IsDeleted);

public sealed record ReleaseCreditListing(
    Guid Id,
    long Version,
    Guid ReleaseId,
    long ReleaseVersion,
    Guid OwnerId,
    ReleaseCreditScope Scope,
    string PersonName,
    string Position,
    bool IsDeleted,
    Guid? AccountId = null);

public sealed record FanSubTeamListing(
    Guid Id,
    long Version,
    string FullName,
    string ShortCode,
    ImmutableArray<string> Members,
    Option<string> WebsiteUrl,
    string Description,
    Option<Guid> LogoId,
    bool IsDeleted,
    long LifecycleToken = 0,
    ImmutableArray<FanSubTeamMemberStatus>? MemberStatuses = null);

public sealed record FanSubTeamMemberAccountLinkDraft(
    Guid TeamId,
    long TeamVersion,
    int MemberIndex,
    Guid AccountId,
    Guid RequestedBy,
    FanSubTeamMemberAccountLinkStatus Status,
    Option<Guid> ReviewedBy,
    Option<DateTimeOffset> ReviewedAt,
    Option<string> DecisionNote,
    Option<Guid> RemovalRequestedBy,
    Option<DateTimeOffset> RemovalRequestedAt);

public sealed record FanSubTeamMemberAccountLinkListing(
    Guid Id,
    long Version,
    Guid TeamId,
    long TeamVersion,
    int MemberIndex,
    string MemberName,
    Guid AccountId,
    Guid RequestedBy,
    FanSubTeamMemberAccountLinkStatus Status,
    Option<Guid> ReviewedBy,
    Option<DateTimeOffset> ReviewedAt,
    Option<string> DecisionNote,
    Option<Guid> RemovalRequestedBy,
    Option<DateTimeOffset> RemovalRequestedAt);

public sealed record CurrentTeamMemberAccountLink(Guid AccountId, int MemberIndex);

public sealed record ReleaseTeamMembershipListing(
    Guid Id,
    long Version,
    Guid ReleaseId,
    long ReleaseVersion,
    Guid TeamId,
    long TeamVersion,
    string TeamFullName,
    string TeamShortCode,
    ImmutableArray<string> TeamMembers,
    Option<string> TeamWebsiteUrl,
    string TeamDescription,
    Option<Guid> TeamLogoId,
    bool IsDeleted);

public sealed record WorkTeamAssignmentListing(
    Guid Id,
    long Version,
    Guid WorkId,
    Guid TeamId,
    long TeamVersion,
    string TeamFullName,
    string TeamShortCode,
    bool TeamIsDeleted);

public sealed record ReleaseChecklistProgress(int Total, int Completed, decimal Percentage);
