using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi.Configuration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

/// <summary>Payload for adding a checklist item to an exact draft release version.</summary>
public sealed record CreateReleaseChecklistItemRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion,
    [property: Required, MaxLength(ReleaseChecklistItem.MaxTextLength)] string Text,
    [property: Required, MaxLength(ReleaseChecklistItem.MaxLocaleLength)] string Locale,
    bool Completed);

/// <summary>Payload for updating a checklist item within its existing release version.</summary>
public sealed record UpdateReleaseChecklistItemRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion,
    [property: Required, MaxLength(ReleaseChecklistItem.MaxTextLength)] string Text,
    [property: Required, MaxLength(ReleaseChecklistItem.MaxLocaleLength)] string Locale,
    bool Completed,
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

/// <summary>Identifies the exact checklist and release versions to remove.</summary>
public sealed record DeleteReleaseChecklistItemRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion,
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

/// <summary>A page of checklist items and progress for one release version.</summary>
public sealed record ReleaseChecklistItemsResponse(
    PageResponse<ReleaseChecklistItemListing> Items,
    ReleaseChecklistProgress? Progress,
    bool IsSubmitted,
    bool CanPublishImmediately);

/// <summary>Payload for adding a team profile version to a release draft.</summary>
public sealed record AddReleaseTeamMembershipRequest(
    [property: Required] Guid TeamId,
    [property: Range(1, long.MaxValue)] long ReleaseVersion,
    [property: Range(1, long.MaxValue)] long TeamVersion);

/// <summary>Identifies the exact membership and release versions to remove.</summary>
public sealed record DeleteReleaseTeamMembershipRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion,
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

/// <summary>A page of team memberships on one release version.</summary>
public sealed record ReleaseTeamMembershipsResponse(PageResponse<ReleaseTeamMembershipListing> Items);

/// <summary>Payload for submitting an exact release version under the signed-in identity.</summary>
public sealed record SubmitReleaseRequest(
    [property: Required] Guid SubmitterTeamId,
    [property: Range(1, long.MaxValue)] long ReleaseVersion);

/// <summary>Identifies the saved submission or published release and its outcome.</summary>
public sealed record CompleteReleaseResponse(Guid Id, long Version, bool Published);

/// <summary>A work unit available for selection by a translation editor.</summary>
public sealed record TranslationWorkUnitChoice(
    Guid Id,
    long Version,
    Guid WorkId,
    string WorkName,
    Guid IntellectualPropertyId,
    string IntellectualPropertyName,
    string Name,
    int Position);

/// <summary>A page of work-unit choices available to translation editors.</summary>
public sealed record TranslationWorkUnitsResponse(PageResponse<TranslationWorkUnitChoice> Items);

/// <summary>A team profile choice available to a translation editor.</summary>
public sealed record TranslationTeamChoice(Guid Id, long Version, string FullName, string ShortCode);

/// <summary>A page of active team profile choices.</summary>
public sealed record TranslationTeamsResponse(PageResponse<TranslationTeamChoice> Items);

/// <summary>A public account label available for an optional release credit link.</summary>
public sealed record TranslationAccountChoice(Guid Id, string Label);

/// <summary>Bounded public account-label search results.</summary>
public sealed record TranslationAccountChoicesResponse(IReadOnlyList<TranslationAccountChoice> Items);

public static class FanSubReleaseEditorEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> ListChecklistItems(
        Guid releaseId,
        [FromQuery] long releaseVersion,
        HttpContext http,
        IFanSubCatalogQueries queries,
        IFanSubReleaseSubmissionQueries submissions,
        IModuleIdentity identity,
        IAuthorizationService authorization,
        IFanSubReleaseCompletionCommands completion,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] bool? completed = null,
        CancellationToken cancellationToken = default)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (releaseVersion < 1 || search?.Length > 100)
        {
            return Results.BadRequest();
        }

        var request = CreateListRequest(page, pageSize, search.ToOption());
        var checklist = await queries.ListReleaseChecklistItems(
            releaseId,
            releaseVersion,
            request,
            cancellationToken: cancellationToken,
            completed: completed.ToOption());
        var progress = await queries.GetReleaseChecklistProgress(releaseId, releaseVersion, cancellationToken);
        var isSubmitted = await submissions.IsSubmitted(releaseId, releaseVersion, cancellationToken);
        var accountId = (await identity.UserId(http)).ToNullable();
        var canModerate = accountId is { } id
            && (await authorization.AuthorizeAsync(
                http.User, null, FanSubModuleNames.ReleaseSubmissionModerationGrant)).Succeeded;
        var canPublishImmediately = accountId is { } actor
            && await completion.CanPublishImmediately(
                releaseId, releaseVersion, actor, canModerate, cancellationToken);
        return Results.Json(new ReleaseChecklistItemsResponse(
            checklist.ToPageResponse(item => item),
            progress.ToNullable(),
            isSubmitted,
            canPublishImmediately));
    }

    [IgnoreETag]
    public static async Task<IResult> CreateChecklistItem(
        Guid releaseId,
        CreateReleaseChecklistItemRequest request,
        HttpContext http,
        IVersionedCommands<ReleaseChecklistItemDraft> commands,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var result = await commands.Create(
            new ReleaseChecklistItemDraft(
                releaseId,
                request.ReleaseVersion,
                request.Text,
                request.Locale,
                request.Completed),
            cancellationToken);
        return result switch
        {
            VersionedSaveResult.Saved saved => Results.Created(
                $"/fansub/manage/releases/{releaseId}/checklist-items?releaseVersion={request.ReleaseVersion}",
                new VersionedSavedResponse(saved.Id.Key, saved.Id.Version)),
            _ => result.ToResult()
        };
    }

    [IgnoreETag]
    public static async Task<IResult> UpdateChecklistItem(
        Guid releaseId,
        Guid id,
        UpdateReleaseChecklistItemRequest request,
        HttpContext http,
        IVersionedCommands<ReleaseChecklistItemDraft> commands,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var result = await commands.Update(
            id,
            request.ExpectedVersion,
            new ReleaseChecklistItemDraft(
                releaseId,
                request.ReleaseVersion,
                request.Text,
                request.Locale,
                request.Completed),
            cancellationToken);
        return result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> DeleteChecklistItem(
        Guid releaseId,
        Guid id,
        DeleteReleaseChecklistItemRequest request,
        HttpContext http,
        ReleaseChecklistItemCommands commands,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var result = await commands.DeleteExact(
            id,
            request.ExpectedVersion,
            releaseId,
            request.ReleaseVersion,
            cancellationToken);
        return result switch
        {
            VersionedSaveResult.Saved => Results.NoContent(),
            _ => result.ToResult()
        };
    }

    [IgnoreETag]
    public static async Task<IResult> ListTeamMemberships(
        Guid releaseId,
        [FromQuery] long releaseVersion,
        HttpContext http,
        IFanSubCatalogQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (releaseVersion < 1 || search?.Length > 100)
        {
            return Results.BadRequest();
        }

        var memberships = await queries.ListReleaseTeamMemberships(
            releaseId,
            releaseVersion,
            CreateListRequest(page, pageSize, search.ToOption()),
            cancellationToken: cancellationToken);
        return Results.Json(new ReleaseTeamMembershipsResponse(
            memberships.ToPageResponse(membership => membership)));
    }

    [IgnoreETag]
    public static async Task<IResult> AddTeamMembership(
        Guid releaseId,
        AddReleaseTeamMembershipRequest request,
        HttpContext http,
        IVersionedCommands<ReleaseTeamMembershipDraft> commands,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var result = await commands.Create(
            new ReleaseTeamMembershipDraft(
                releaseId,
                request.ReleaseVersion,
                request.TeamId,
                request.TeamVersion),
            cancellationToken);
        return result switch
        {
            VersionedSaveResult.Saved saved => Results.Created(
                $"/fansub/manage/releases/{releaseId}/teams?releaseVersion={request.ReleaseVersion}",
                new VersionedSavedResponse(saved.Id.Key, saved.Id.Version)),
            _ => result.ToResult()
        };
    }

    [IgnoreETag]
    public static async Task<IResult> DeleteTeamMembership(
        Guid releaseId,
        Guid id,
        DeleteReleaseTeamMembershipRequest request,
        HttpContext http,
        ReleaseTeamMembershipCommands commands,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var result = await commands.DeleteExact(
            id,
            request.ExpectedVersion,
            releaseId,
            request.ReleaseVersion,
            cancellationToken);
        return result switch
        {
            VersionedSaveResult.Saved => Results.NoContent(),
            _ => result.ToResult()
        };
    }

    [IgnoreETag]
    public static async Task<IResult> Submit(
        Guid releaseId,
        SubmitReleaseRequest request,
        HttpContext http,
        IModuleIdentity identity,
        IFanSubReleaseSubmissionCommands commands,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var submitterId = (await identity.UserId(http)).ToNullable();
        if (submitterId is null)
        {
            return Results.Unauthorized();
        }

        var result = await commands.Submit(
            releaseId,
            request.ReleaseVersion,
            request.SubmitterTeamId,
            submitterId.Value,
            cancellationToken);
        return result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> Complete(
        Guid releaseId,
        SubmitReleaseRequest request,
        HttpContext http,
        IModuleIdentity identity,
        IAuthorizationService authorization,
        IFanSubReleaseCompletionCommands commands,
        IOptionsSnapshot<FanSubConfiguration> configuration,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var accountId = (await identity.UserId(http)).ToNullable();
        if (accountId is null)
        {
            return Results.Unauthorized();
        }

        var canModerate = (await authorization.AuthorizeAsync(
            http.User, null, FanSubModuleNames.ReleaseSubmissionModerationGrant)).Succeeded;
        var limits = configuration.Value;
        var (result, published) = await commands.Complete(
            releaseId, request.ReleaseVersion, request.SubmitterTeamId, accountId.Value, canModerate,
            checked((int)limits.MaxPageImageBytes), limits.MaxReleaseArchiveBytes, cancellationToken);
        return result switch
        {
            VersionedSaveResult.Saved saved => Results.Ok(new CompleteReleaseResponse(
                saved.Id.Key, saved.Id.Version, published)),
            VersionedSaveResult.Rejected { Reason: FanSubRejections.ReleaseArchiveTooLarge
                or FanSubRejections.ReleaseDeliveryTooLarge } =>
                Results.Json(new ReleaseArchiveLimitResponse(limits.MaxReleaseArchiveBytes),
                    statusCode: StatusCodes.Status413PayloadTooLarge),
            VersionedSaveResult.Rejected { Reason: FanSubRejections.ReleasePageTooLarge } =>
                Results.Json(new ReleasePageLimitResponse(limits.MaxPageImageBytes),
                    statusCode: StatusCodes.Status413PayloadTooLarge),
            _ => result.ToResult()
        };
    }

    [IgnoreETag]
    public static async Task<IResult> ListWorkUnitChoices(
        HttpContext http,
        IFanSubCatalogQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (search?.Length > 100)
        {
            return Results.BadRequest();
        }

        var results = await queries.ListTranslationWorkUnits(
            CreateListRequest(page, pageSize, search.ToOption()),
            cancellationToken);
        return Results.Json(new TranslationWorkUnitsResponse(
            results.ToPageResponse(ToChoice)));
    }

    [IgnoreETag]
    public static async Task<IResult> ListTeamChoices(
        HttpContext http,
        IFanSubCatalogQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (search?.Length > 100)
        {
            return Results.BadRequest();
        }

        var teams = await queries.ListTeams(
            CreateListRequest(page, pageSize, search.ToOption()),
            DeletionState.Active,
            cancellationToken);
        return Results.Json(new TranslationTeamsResponse(
            teams.ToPageResponse(team => new TranslationTeamChoice(
                team.Id,
                team.Version,
                team.FullName,
                team.ShortCode))));
    }

    [IgnoreETag]
    public static async Task<IResult> SearchAccounts(
        HttpContext http,
        IModuleUsers users,
        [FromQuery] string? query = null,
        CancellationToken cancellationToken = default)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var term = query?.Trim();
        if (term is null || term.Length is < 2 or > 100)
        {
            return Results.BadRequest();
        }

        var labels = await users.SearchPublicLabels(term, 20, cancellationToken);
        return Results.Json(new TranslationAccountChoicesResponse(
            labels.Select(label => new TranslationAccountChoice(label.Id, label.Label)).ToList()));
    }

    private static ListRequest CreateListRequest(
        int? page,
        int? pageSize,
        Option<string> search = default) =>
        new(
            Flipper.Create(
                page.ToOption(),
                pageSize.ToOption(),
                ManagedListExtensions.DefaultPageSize,
                ManagedListExtensions.MaxPageSize),
            search,
            None);

    private static TranslationWorkUnitChoice ToChoice(TranslationWorkUnitListing unit) =>
        new(
            unit.Id,
            unit.Version,
            unit.WorkId,
            unit.WorkName,
            unit.IntellectualPropertyId,
            unit.IntellectualPropertyName,
            unit.Name,
            unit.Position);
}
