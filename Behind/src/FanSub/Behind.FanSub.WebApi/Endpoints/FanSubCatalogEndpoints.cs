using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

public sealed record IntellectualPropertyRequest(
    [property: Required, MaxLength(IntellectualProperty.MaxNameLength)] string Name,
    [property: Required(AllowEmptyStrings = true),
        MaxLength(IntellectualProperty.MaxDescriptionLength)] string Description);

public sealed record UpdateIntellectualPropertyRequest(
    [property: Required, MaxLength(IntellectualProperty.MaxNameLength)] string Name,
    [property: Required(AllowEmptyStrings = true),
        MaxLength(IntellectualProperty.MaxDescriptionLength)] string Description,
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

public sealed record WorkRequest(
    [property: Required, MaxLength(Work.MaxNameLength)] string Name,
    [property: Required(AllowEmptyStrings = true),
        MaxLength(Work.MaxDescriptionLength)] string Description,
    [property: EnumDataType(typeof(WorkKind))] WorkKind Kind,
    WorkStatus? Status = null,
    IReadOnlyList<WorkTranslationProgressRequest>? TranslationProgress = null);

public sealed record UpdateWorkRequest(
    [property: Required, MaxLength(Work.MaxNameLength)] string Name,
    [property: Required(AllowEmptyStrings = true),
        MaxLength(Work.MaxDescriptionLength)] string Description,
    [property: EnumDataType(typeof(WorkKind))] WorkKind Kind,
    [property: Range(1, long.MaxValue)] long ExpectedVersion,
    WorkStatus? Status = null,
    IReadOnlyList<WorkTranslationProgressRequest>? TranslationProgress = null);

/// <summary>Manual translation counts for one language; unknown counts are null.</summary>
public sealed record WorkTranslationProgressRequest(
    string Locale, int? CompletedUnits, int? TotalUnits, int? CompletedGroups, int? TotalGroups);

/// <summary>Manual translation counts for one language; unknown counts are null.</summary>
public sealed record WorkTranslationProgressResponse(
    string Locale, int? CompletedUnits, int? TotalUnits, int? CompletedGroups, int? TotalGroups);

public sealed record WorkUnitRequest(
    [property: Required, MaxLength(WorkUnit.MaxNameLength)] string Name,
    [property: Range(0, int.MaxValue)] int Position,
    bool? IsFiller = null);

public sealed record UpdateWorkUnitRequest(
    [property: Required, MaxLength(WorkUnit.MaxNameLength)] string Name,
    [property: Range(0, int.MaxValue)] int Position,
    [property: Range(1, long.MaxValue)] long ExpectedVersion,
    bool? IsFiller = null);

public sealed record WorkGroupRequest(
    [property: Required, MaxLength(WorkGroup.MaxNameLength)] string Name,
    [property: Range(0, int.MaxValue)] int Position)
{
    public JsonElement TotalUnits { get; init; }
}

public sealed record UpdateWorkGroupRequest(
    [property: Required, MaxLength(WorkGroup.MaxNameLength)] string Name,
    [property: Range(0, int.MaxValue)] int Position,
    [property: Range(1, long.MaxValue)] long ExpectedVersion)
{
    public JsonElement TotalUnits { get; init; }
}

public sealed record SetWorkUnitGroupRequest(
    [property: Range(1, long.MaxValue)] long ExpectedVersion,
    [property: JsonRequired] Guid? GroupId);

public sealed record WorkRelationshipRequest(
    [property: EnumDataType(typeof(WorkRelationshipKind))] WorkRelationshipKind Kind);

public sealed record UpdateWorkRelationshipRequest(
    [property: EnumDataType(typeof(WorkRelationshipKind))] WorkRelationshipKind Kind,
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

public sealed record CatalogAliasRequest(
    Guid OwnerId,
    [property: Required, EnumDataType(typeof(CatalogAliasOwnerScope))]
    CatalogAliasOwnerScope? OwnerScope,
    [property: Required, MaxLength(CatalogAlias.MaxNameLength)] string Name);

public sealed record UpdateCatalogAliasRequest(
    Guid OwnerId,
    [property: Required, EnumDataType(typeof(CatalogAliasOwnerScope))]
    CatalogAliasOwnerScope? OwnerScope,
    [property: Required, MaxLength(CatalogAlias.MaxNameLength)] string Name,
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

public sealed record IntellectualPropertyResponse(
    Guid Id,
    long Version,
    string Name,
    string Description,
    bool IsDeleted,
    string? CoverImageUrl,
    long LifecycleToken);

public sealed record IntellectualPropertiesResponse(PageResponse<IntellectualPropertyResponse> Items);

public sealed record WorkResponse(
    Guid Id,
    long Version,
    Guid IntellectualPropertyId,
    string IntellectualPropertyName,
    string Name,
    string Description,
    WorkKind Kind,
    bool IsDeleted,
    string? CoverImageUrl = null,
    WorkStatus Status = WorkStatus.Active,
    IReadOnlyList<WorkTranslationProgressResponse>? TranslationProgress = null,
    long LifecycleToken = 0);

public sealed record WorksResponse(PageResponse<WorkResponse> Items);

public sealed record WorkUnitsResponse(PageResponse<WorkUnitResponse> Items);

public sealed record WorkGroupsResponse(WorkKind WorkKind, PageResponse<WorkGroupResponse> Items);

public sealed record WorkGroupResponse(Guid Id, long Version, Guid WorkId, string Name, int Position,
    int? TotalUnits = null, string? CoverImageUrl = null, bool HasFiller = false, bool HasNonFiller = false,
    bool IsDeleted = false, long LifecycleToken = 0);

public sealed record WorkUnitResponse(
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
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CoverImageUrl = null,
    long LifecycleToken = 0);

public sealed record WorkRelationshipsResponse(PageResponse<WorkRelationshipResponse> Items);

public sealed record CatalogAliasesResponse(PageResponse<CatalogAliasResponse> Items);

public sealed record CatalogAliasResponse(
    Guid Id,
    long Version,
    Guid OwnerId,
    CatalogAliasOwnerScope OwnerScope,
    string Name,
    bool IsDeleted,
    long LifecycleToken = 0);

public sealed record WorkRelationshipResponse(
    Guid Id,
    long Version,
    Guid SourceWorkId,
    string SourceWorkName,
    Guid TargetWorkId,
    string TargetWorkName,
    WorkRelationshipKind Kind,
    bool IsDeleted,
    long LifecycleToken = 0);

public static class FanSubCatalogEndpoints
{
    [IgnoreETag]
    public static Task<IResult> ManageIntellectualProperties(
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] bool deleted = false,
        [FromQuery] string? letter = null) =>
        httpContext.WithManagedList(
            authorization,
            search,
            letter,
            deleted,
            async query =>
            {
                var results = await queries.ListIntellectualProperties(
                    CreateListRequest(page, pageSize, query.Search, query.Letter),
                    query.State,
                    httpContext.RequestAborted,
                    includeLifecycleTokens: true);

                return Results.Json(new IntellectualPropertiesResponse(
                    results.ToPageResponse(ToResponse)));
            });

    [IgnoreETag]
    public static async Task<IResult> CreateIntellectualProperty(
        IntellectualPropertyRequest request,
        HttpContext httpContext,
        IVersionedCommands<IntellectualPropertyDraft> commands) =>
        (await commands.Create(
            new IntellectualPropertyDraft(request.Name, request.Description),
            httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> UpdateIntellectualProperty(
        Guid id,
        UpdateIntellectualPropertyRequest request,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IVersionedCommands<IntellectualPropertyDraft> commands)
    {
        var property = (await queries.FindIntellectualProperty(id, httpContext.RequestAborted))
            .ToNullable();
        if (property is null)
        {
            return Results.NotFound();
        }

        return (await commands.Update(
            id,
            request.ExpectedVersion,
            new IntellectualPropertyDraft(
                request.Name,
                request.Description,
                property.HeaderImageId is { } imageId ? Some(imageId) : None,
                property.CoverImageId is { } coverImageId ? Some(coverImageId) : None),
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static Task<IResult> ManageWorks(
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] Guid? intellectualPropertyId = null,
        [FromQuery] bool deleted = false) =>
        httpContext.WithManagedList(
            authorization,
            search,
            null,
            deleted,
            async query =>
            {
                var results = await queries.ListWorks(
                    CreateListRequest(page, pageSize, query.Search),
                    intellectualPropertyId.ToOption(),
                    query.State,
                    httpContext.RequestAborted,
                    includeLifecycleTokens: true);

                return Results.Json(new WorksResponse(results.ToPageResponse(ToResponse)));
            });

    [IgnoreETag]
    public static async Task<IResult> CreateWork(
        Guid intellectualPropertyId,
        WorkRequest request,
        HttpContext httpContext,
        IVersionedCommands<WorkDraft> commands)
    {
        if (request.TranslationProgress?.Any(item => item is null) == true)
        {
            return Results.BadRequest();
        }
        return (await commands.Create(
            new WorkDraft(request.Name, request.Description, request.Kind, intellectualPropertyId,
                Status: request.Status ?? WorkStatus.Active,
                TranslationProgress: ToProgress(request.TranslationProgress)),
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> UpdateWork(
        Guid intellectualPropertyId,
        Guid id,
        UpdateWorkRequest request,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IVersionedCommands<WorkDraft> commands)
    {
        var work = (await queries.FindWork(id, httpContext.RequestAborted)).ToNullable();
        if (work is null || work.IntellectualPropertyId != intellectualPropertyId)
        {
            return Results.NotFound();
        }
        if (request.TranslationProgress?.Any(item => item is null) == true)
        {
            return Results.BadRequest();
        }

        return (await commands.Update(
            id,
            request.ExpectedVersion,
            new WorkDraft(
                request.Name,
                request.Description,
                request.Kind,
                intellectualPropertyId,
                work.CoverImageId is { } coverImageId ? Some(coverImageId) : None,
                request.Status ?? work.Status,
                request.TranslationProgress is null ? work.TranslationProgress : ToProgress(request.TranslationProgress)),
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static Task<IResult> ManageCatalogAliases(
        [FromQuery] CatalogAliasOwnerScope ownerScope,
        [FromQuery] Guid ownerId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] bool deleted = false,
        [FromQuery] string? search = null) =>
        httpContext.WithManagedList(
            authorization,
            search,
            null,
            deleted,
            async query =>
            {
                var results = await queries.ListCatalogAliases(
                    ownerScope,
                    ownerId,
                    CreateListRequest(page, pageSize, query.Search),
                    query.State,
                    httpContext.RequestAborted,
                    includeLifecycleTokens: true);

                return Results.Json(new CatalogAliasesResponse(results.ToPageResponse(ToResponse)));
            });

    [IgnoreETag]
    public static async Task<IResult> CreateCatalogAlias(
        CatalogAliasRequest request,
        HttpContext httpContext,
        IVersionedCommands<CatalogAliasDraft> commands) =>
        (await commands.Create(
            new CatalogAliasDraft(
                request.OwnerId,
                request.OwnerScope!.Value,
                request.Name),
            httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> UpdateCatalogAlias(
        Guid id,
        UpdateCatalogAliasRequest request,
        HttpContext httpContext,
        IVersionedCommands<CatalogAliasDraft> commands) =>
        (await commands.Update(
            id,
            request.ExpectedVersion,
            new CatalogAliasDraft(
                request.OwnerId,
                request.OwnerScope!.Value,
                request.Name),
            httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static Task<IResult> ManageWorkGroups(
        Guid workId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] bool? isFiller = null,
        [FromQuery] bool deleted = false) =>
        httpContext.WithManagedList(
            authorization,
            search,
            null,
            deleted,
            async query =>
            {
                var work = (await queries.FindWork(workId, httpContext.RequestAborted)).ToNullable();
                if (work is null)
                {
                    return Results.NotFound();
                }
                var groups = await queries.ListWorkGroups(
                    workId,
                    CreateListRequest(page, pageSize, query.Search),
                    httpContext.RequestAborted,
                    isFiller.ToOption(),
                    query.State,
                    includeLifecycleTokens: true);
                return Results.Json(new WorkGroupsResponse(work.Kind, groups.ToPageResponse(item =>
                    new WorkGroupResponse(item.Id, item.Version, item.WorkId, item.Name, item.Position, item.TotalUnits,
                        item.CoverImageId is { } imageId
                            ? FanSubCatalogCoverEndpoints.WorkGroupManagementCoverUrl(item.WorkId, item.Id, imageId)
                            : null,
                        item.HasFiller, item.HasNonFiller, item.IsDeleted, item.LifecycleToken))));
            });

    [IgnoreETag]
    public static async Task<IResult> CreateWorkGroup(
        Guid workId,
        WorkGroupRequest request,
        HttpContext httpContext,
        IVersionedCommands<WorkGroupDraft> commands)
    {
        if (!TryGroupTotal(request.TotalUnits, null, out var total))
        {
            return Results.BadRequest();
        }
        return (await commands.Create(
            new WorkGroupDraft(request.Name, request.Position, workId, total),
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> UpdateWorkGroup(
        Guid workId,
        Guid id,
        UpdateWorkGroupRequest request,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IVersionedCommands<WorkGroupDraft> commands)
    {
        var group = (await queries.FindWorkGroup(id, httpContext.RequestAborted)).ToNullable();
        if (group is null || group.WorkId != workId)
        {
            return Results.NotFound();
        }
        if (!TryGroupTotal(request.TotalUnits, group.TotalUnits, out var total))
        {
            return Results.BadRequest();
        }
        return (await commands.Update(id, request.ExpectedVersion,
            new WorkGroupDraft(request.Name, request.Position, workId, total,
                group.CoverImageId is { } imageId ? Some(imageId) : None),
            httpContext.RequestAborted)).ToResult();
    }

    private static bool TryGroupTotal(JsonElement value, int? current, out int? total)
    {
        total = current;
        if (value.ValueKind == JsonValueKind.Undefined)
        {
            return true;
        }
        if (value.ValueKind == JsonValueKind.Null)
        {
            total = null;
            return true;
        }
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetInt32(out var count) || count < 0)
        {
            return false;
        }
        total = count;
        return true;
    }

    [IgnoreETag]
    public static async Task<IResult> SetWorkUnitGroup(
        Guid workId,
        Guid id,
        SetWorkUnitGroupRequest request,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IFanSubWorkUnitGroupingCommands commands)
    {
        var unit = (await queries.FindWorkUnit(id, httpContext.RequestAborted)).ToNullable();
        if (unit is null || unit.WorkId != workId)
        {
            return Results.NotFound();
        }
        return (await commands.SetGroup(
            id, request.ExpectedVersion, request.GroupId.ToOption(),
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static Task<IResult> ManageWorkUnits(
        Guid workId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] bool deleted = false,
        [FromQuery] string? search = null,
        [FromQuery] Guid? groupId = null,
        [FromQuery] bool ungrouped = false,
        [FromQuery] bool? isFiller = null)
    {
        if ((groupId.HasValue && ungrouped) || groupId == Guid.Empty)
        {
            return Task.FromResult<IResult>(Results.BadRequest());
        }
        return httpContext.WithManagedList(
            authorization,
            search,
            null,
            deleted,
            async query =>
            {
                var results = await queries.ListWorkUnits(
                    workId,
                    CreateListRequest(page, pageSize, query.Search),
                    query.State,
                    httpContext.RequestAborted,
                    groupId.ToOption(),
                    ungrouped,
                    isFiller.ToOption(),
                    includeLifecycleTokens: true);

                return Results.Json(new WorkUnitsResponse(results.ToPageResponse(ToResponse)));
            });
    }

    [IgnoreETag]
    public static async Task<IResult> CreateWorkUnit(
        Guid workId,
        WorkUnitRequest request,
        HttpContext httpContext,
        IVersionedCommands<WorkUnitDraft> commands) =>
        (await commands.Create(
            new WorkUnitDraft(request.Name, request.Position, workId, IsFiller: request.IsFiller.ToOption()),
            httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> UpdateWorkUnit(
        Guid workId,
        Guid id,
        UpdateWorkUnitRequest request,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IVersionedCommands<WorkUnitDraft> commands)
    {
        var matchesOwner = (await queries.FindWorkUnit(id, httpContext.RequestAborted))
            .Match(() => false, unit => unit.WorkId == workId);
        if (!matchesOwner)
        {
            return Results.NotFound();
        }

        return (await commands.Update(
            id,
            request.ExpectedVersion,
            new WorkUnitDraft(request.Name, request.Position, workId, IsFiller: request.IsFiller.ToOption()),
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static Task<IResult> ManageWorkRelationships(
        Guid workId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] bool deleted = false,
        [FromQuery] string? search = null,
        [FromQuery] WorkRelationshipKind? kind = null)
    {
        if (kind.HasValue && !Enum.IsDefined(kind.Value))
        {
            return Task.FromResult<IResult>(Results.BadRequest());
        }
        return httpContext.WithManagedList(
            authorization,
            search,
            null,
            deleted,
            async query =>
            {
                var results = await queries.ListWorkRelationships(
                    workId,
                    CreateListRequest(page, pageSize, query.Search),
                    query.State,
                    httpContext.RequestAborted,
                    kind.ToOption(),
                    includeLifecycleTokens: true);

                return Results.Json(
                    new WorkRelationshipsResponse(results.ToPageResponse(ToResponse)));
            });
    }

    [IgnoreETag]
    public static async Task<IResult> CreateWorkRelationship(
        Guid sourceWorkId,
        Guid targetWorkId,
        WorkRelationshipRequest request,
        HttpContext httpContext,
        IVersionedCommands<WorkRelationshipDraft> commands) =>
        (await commands.Create(
            new WorkRelationshipDraft(sourceWorkId, targetWorkId, request.Kind),
            httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> UpdateWorkRelationship(
        Guid sourceWorkId,
        Guid targetWorkId,
        Guid id,
        UpdateWorkRelationshipRequest request,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IVersionedCommands<WorkRelationshipDraft> commands)
    {
        var matchesWorks = (await queries.FindWorkRelationship(id, httpContext.RequestAborted))
            .Match(
                () => false,
                relationship => relationship.SourceWorkId == sourceWorkId
                                && relationship.TargetWorkId == targetWorkId);
        if (!matchesWorks)
        {
            return Results.NotFound();
        }

        return (await commands.Update(
            id,
            request.ExpectedVersion,
            new WorkRelationshipDraft(sourceWorkId, targetWorkId, request.Kind),
            httpContext.RequestAborted)).ToResult();
    }

    private static ListRequest CreateListRequest(
        int? page,
        int? pageSize,
        Option<string> search,
        Option<string> letter = default) =>
        new(
            Flipper.Create(
                page.ToOption(),
                pageSize.ToOption(),
                ManagedListExtensions.DefaultPageSize,
                ManagedListExtensions.MaxPageSize),
            search,
            letter);

    private static IntellectualPropertyResponse ToResponse(IntellectualPropertyListing item) =>
        new(
            item.Id,
            item.Version,
            item.Name,
            item.Description,
            item.IsDeleted,
            !item.IsDeleted && item.CoverImageId is { } imageId
                ? $"/fansub/manage/intellectual-properties/{item.Id}/cover-images/{imageId}"
                : null,
            item.LifecycleToken);

    private static WorkResponse ToResponse(WorkListing item) =>
        new(
            item.Id,
            item.Version,
            item.IntellectualPropertyId,
            item.IntellectualPropertyName,
            item.Name,
            item.Description,
            item.Kind,
            item.IsDeleted,
            !item.IsDeleted && item.CoverImageId is { } imageId
                ? $"/fansub/manage/intellectual-properties/{item.IntellectualPropertyId}/works/{item.Id}/cover-images/{imageId}"
                : null,
            item.Status,
            ProgressResponse(item.TranslationProgress),
            item.LifecycleToken);

    private static ImmutableArray<WorkTranslationProgress> ToProgress(
        IReadOnlyList<WorkTranslationProgressRequest>? progress) =>
        progress is null ? [] : progress.Select(item => new WorkTranslationProgress(
            item.Locale, item.CompletedUnits.ToOption(), item.TotalUnits.ToOption(),
            item.CompletedGroups.ToOption(), item.TotalGroups.ToOption())).ToImmutableArray();

    internal static IReadOnlyList<WorkTranslationProgressResponse> ProgressResponse(
        ImmutableArray<WorkTranslationProgress> progress) =>
        progress.IsDefault ? [] : progress.Select(item => new WorkTranslationProgressResponse(
            item.Locale, item.CompletedUnits.ToNullable(), item.TotalUnits.ToNullable(),
            item.CompletedGroups.ToNullable(), item.TotalGroups.ToNullable())).ToArray();

    private static WorkUnitResponse ToResponse(WorkUnitListing item) =>
        new(item.Id, item.Version, item.WorkId, item.WorkName, item.Name, item.Position, item.IsDeleted,
            item.GroupId, item.GroupName, item.IsFiller,
            !item.IsDeleted && item.CoverImageId is { } imageId
                ? FanSubCatalogCoverEndpoints.WorkUnitManagementCoverUrl(item.WorkId, item.Id, imageId)
                : null,
            item.LifecycleToken);

    private static WorkRelationshipResponse ToResponse(WorkRelationshipListing item) =>
        new(
            item.Id,
            item.Version,
            item.SourceWorkId,
            item.SourceWorkName,
            item.TargetWorkId,
            item.TargetWorkName,
            item.Kind,
            item.IsDeleted,
            item.LifecycleToken);

    private static CatalogAliasResponse ToResponse(CatalogAliasListing item) =>
        new(item.Id, item.Version, item.OwnerId, item.OwnerScope, item.Name, item.IsDeleted, item.LifecycleToken);
}
