using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

/// <summary>A credit on a draft release, optionally linked to a user account.</summary>
public sealed record CreateReleaseCreditRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion,
    Guid OwnerId,
    [property: Required, MaxLength(ReleaseCredit.MaxPersonNameLength)] string PersonName,
    [property: Required, MaxLength(ReleaseCredit.MaxPositionLength)] string Position,
    [property: EnumDataType(typeof(ReleaseCreditScope))] ReleaseCreditScope Scope,
    Guid? AccountId);

/// <summary>A page of release credits.</summary>
public sealed record ReleaseCreditsResponse(PageResponse<ReleaseCreditListing> Credits);

public static class FanSubReleaseCreditEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> List(
        Guid releaseId,
        [FromQuery] long releaseVersion,
        HttpContext http,
        IFanSubCatalogQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] ReleaseCreditScope? scope = null)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (releaseVersion < 1 || search?.Length > 100 || (scope.HasValue && !Enum.IsDefined(scope.Value)))
        {
            return Results.BadRequest();
        }

        var request = new ListRequest(
            Flipper.Create(page.ToOption(), pageSize.ToOption(),
                ManagedListExtensions.DefaultPageSize, ManagedListExtensions.MaxPageSize),
            search.ToOption(),
            None);
        var credits = await queries.ListReleaseCredits(
            releaseId, releaseVersion, request, cancellationToken: http.RequestAborted, creditScope: scope.ToOption());
        return Results.Json(new ReleaseCreditsResponse(credits.ToPageResponse(credit => credit)));
    }

    [IgnoreETag]
    public static async Task<IResult> Create(
        Guid releaseId,
        CreateReleaseCreditRequest request,
        HttpContext http,
        IModuleUsers users,
        IVersionedCommands<ReleaseCreditDraft> commands)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (request.AccountId is { } accountId
            && (accountId == Guid.Empty
                || !(await users.Find([accountId], http.RequestAborted)).Any(user => user.Id == accountId)))
        {
            return Results.BadRequest();
        }

        var result = await commands.Create(
            new ReleaseCreditDraft(releaseId, request.ReleaseVersion, request.OwnerId,
                request.PersonName, request.Position, request.Scope, request.AccountId),
            http.RequestAborted);
        return result switch
        {
            VersionedSaveResult.Saved saved => Results.Created(
                $"/fansub/manage/releases/{releaseId}/credits?releaseVersion={request.ReleaseVersion}",
                new VersionedSavedResponse(saved.Id.Key, saved.Id.Version)),
            _ => result.ToResult()
        };
    }
}
