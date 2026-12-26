using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Storage;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

/// <summary>One file or external address belonging to an exact release version.</summary>
public sealed record ReleaseDeliveryResponse(
    Guid Id,
    long Version,
    ReleaseDeliveryKind Kind,
    string Name,
    string? Address,
    string? DownloadUrl,
    long LifecycleToken = 0);

/// <summary>Delivery items belonging to a release version.</summary>
public sealed record ReleaseDeliveriesResponse(
    IReadOnlyList<ReleaseDeliveryResponse> Items, ReleaseListing? Release = null);

/// <summary>A link to add to the current release draft.</summary>
public sealed record CreateReleaseDeliveryLinkRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion,
    [property: Required] Guid TeamId,
    [property: Required, MaxLength(ReleaseDeliveryItem.MaxNameLength)] string Name,
    [property: Required, MaxLength(ReleaseDeliveryItem.MaxAddressLength)] string Address);

/// <summary>The observed draft and delivery-item versions.</summary>
public sealed record DeleteReleaseDeliveryRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion,
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

public sealed record DeleteReleaseDeliveryObservedRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion,
    [property: Range(1, long.MaxValue)] long ExpectedVersion,
    [property: Range(0, long.MaxValue)] long ExpectedLifecycleToken);

public sealed record RestoreReleaseDeliveryObservedRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion,
    [property: Range(1, long.MaxValue)] long ExpectedVersion,
    [property: Range(0, long.MaxValue)] long ExpectedLifecycleToken);

public sealed record HardDeleteReleaseDeliveryObservedRequest(
    [property: Range(1, long.MaxValue)] long ExpectedVersion,
    [property: Range(0, long.MaxValue)] long ExpectedLifecycleToken);

public static class FanSubReleaseDeliveryEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> ListDraft(
        Guid releaseId,
        long releaseVersion,
        HttpContext http,
        IFanSubReleaseDeliveryQueries queries,
        IAuthorizationService authorization,
        [FromQuery] bool deleted = false)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (releaseVersion < 1) return Results.BadRequest();
        return await http.WithDeletionState(authorization, deleted, async state =>
            ToResponse(
                await queries.ListDraft(releaseId, releaseVersion, http.RequestAborted, state),
                item => $"/fansub/manage/releases/{releaseId}/deliveries/{item.Id}/file?releaseVersion={releaseVersion}"));
    }

    [IgnoreETag]
    public static async Task<IResult> ListPublished(
        Guid releaseId, HttpContext http, IFanSubReleaseDeliveryQueries queries, IFanSubCatalogQueries catalog)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var releases = await catalog.ResolvePublicReleases([releaseId], http.RequestAborted);
        var release = releases.SingleOrDefault();
        if (release is null) return Results.NotFound();
        var items = await queries.ListPublished(releaseId, http.RequestAborted);
        if (items.Match(() => false, found => found.Any(item => item.ReleaseVersion != release.Version)))
        {
            return Results.Conflict();
        }
        return ToResponse(items,
            item => $"/fansub/reader/releases/{releaseId}/deliveries/{item.Id}/file", release);
    }

    [IgnoreETag]
    public static async Task<IResult> ListSubmission(
        Guid submissionId, HttpContext http, IFanSubReleaseDeliveryQueries queries)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        return ToResponse(await queries.ListSubmission(submissionId, http.RequestAborted),
            item => $"/fansub/moderation/release-submissions/{submissionId}/deliveries/{item.Id}/file");
    }

    [IgnoreETag]
    public static async Task<IResult> AddLink(
        Guid releaseId, CreateReleaseDeliveryLinkRequest request, HttpContext http,
        IModuleIdentity identity, IFanSubReleaseDeliveryCommands commands)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var accountId = (await identity.UserId(http)).ToNullable();
        if (accountId is null) return Results.Unauthorized();
        var result = await commands.AddLink(releaseId, request.ReleaseVersion, request.TeamId, accountId.Value,
            request.Name, request.Address, http.RequestAborted);
        return Created(result, $"/fansub/manage/releases/{releaseId}/deliveries?releaseVersion={request.ReleaseVersion}");
    }

    [IgnoreETag]
    public static async Task<IResult> Upload(
        Guid releaseId, Guid teamId, long releaseVersion, string? fileName, HttpContext http,
        IModuleIdentity identity, IFanSubReleaseDeliveryCommands commands,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (releaseVersion < 1) return Results.BadRequest();
        var maximumBytes = configuration.Value.MaxReleaseArchiveBytes;
        if (http.Request.ContentLength is { } length && length > maximumBytes) return TooLarge(maximumBytes);
        var accountId = (await identity.UserId(http)).ToNullable();
        if (accountId is null) return Results.Unauthorized();
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } requestSize)
        {
            requestSize.MaxRequestBodySize = maximumBytes;
        }
        var (content, tooLarge) = await FanSubReleasePageEndpoints.ReadBounded(
            http.Request.Body, maximumBytes, http.RequestAborted);
        if (tooLarge) return TooLarge(maximumBytes);
        if (content is null) return Results.BadRequest();
        var safeName = fileName.ToOption().ToSafeFileName("download", IModuleFiles.MaxFileNameLength);
        var result = await commands.AddFile(releaseId, releaseVersion, teamId, accountId.Value,
            safeName, content, maximumBytes, http.RequestAborted);
        return Created(result, $"/fansub/manage/releases/{releaseId}/deliveries?releaseVersion={releaseVersion}");
    }

    [IgnoreETag]
    public static async Task<IResult> Delete(
        Guid releaseId, Guid itemId, DeleteReleaseDeliveryRequest request,
        HttpContext http, IFanSubReleaseDeliveryCommands commands)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var result = await commands.Delete(releaseId, request.ReleaseVersion, itemId, request.ExpectedVersion, http.RequestAborted);
        return result is VersionedSaveResult.Saved ? Results.NoContent() : result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> DeleteObserved(
        Guid releaseId,
        Guid itemId,
        DeleteReleaseDeliveryObservedRequest request,
        HttpContext http,
        IFanSubReleaseDeliveryCommands commands)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var result = await commands.DeleteObserved(
            releaseId,
            request.ReleaseVersion,
            itemId,
            request.ExpectedVersion,
            request.ExpectedLifecycleToken,
            http.RequestAborted);
        return result is VersionedSaveResult.Saved ? Results.NoContent() : result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> RestoreObserved(
        Guid releaseId,
        Guid itemId,
        RestoreReleaseDeliveryObservedRequest request,
        HttpContext http,
        IFanSubReleaseDeliveryCommands commands)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var result = await commands.RestoreObserved(
            releaseId,
            request.ReleaseVersion,
            itemId,
            request.ExpectedVersion,
            request.ExpectedLifecycleToken,
            http.RequestAborted);
        return result is VersionedSaveResult.Saved ? Results.NoContent() : result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> HardDelete(
        Guid releaseId, Guid itemId, HttpContext http, IFanSubReleaseDeliveryCommands commands)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        return (await commands.HardDeleteItem(releaseId, itemId, http.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> HardDeleteObserved(
        Guid releaseId,
        Guid itemId,
        HardDeleteReleaseDeliveryObservedRequest request,
        HttpContext http,
        IFanSubReleaseDeliveryCommands commands)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        return (await commands.HardDeleteItemObserved(
            releaseId, itemId, request.ExpectedVersion, request.ExpectedLifecycleToken, http.RequestAborted))
            .ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> DownloadDraft(
        Guid releaseId, Guid itemId, long releaseVersion, HttpContext http,
        IFanSubReleaseDeliveryQueries queries, IModuleFiles files, IOptionsSnapshot<FanSubConfiguration> configuration) =>
        await Download(await queries.ListDraft(releaseId, releaseVersion, http.RequestAborted),
            itemId, http, files, configuration);

    [IgnoreETag]
    public static async Task<IResult> DownloadPublished(
        Guid releaseId, Guid itemId, HttpContext http,
        IFanSubReleaseDeliveryQueries queries, IModuleFiles files, IOptionsSnapshot<FanSubConfiguration> configuration) =>
        await Download(await queries.ListPublished(releaseId, http.RequestAborted),
            itemId, http, files, configuration);

    [IgnoreETag]
    public static async Task<IResult> DownloadSubmission(
        Guid submissionId, Guid itemId, HttpContext http,
        IFanSubReleaseDeliveryQueries queries, IModuleFiles files, IOptionsSnapshot<FanSubConfiguration> configuration) =>
        await Download(await queries.ListSubmission(submissionId, http.RequestAborted),
            itemId, http, files, configuration);

    private static IResult ToResponse(
        Option<IReadOnlyList<ReleaseDeliveryListing>> items, Func<ReleaseDeliveryListing, string> url,
        ReleaseListing? release = null) =>
        items.Match(() => Results.NotFound(), found => Results.Json(new ReleaseDeliveriesResponse(
            found.Select(item => new ReleaseDeliveryResponse(
                item.Id, item.Version, item.Kind, item.Name, item.Address,
                item.Kind == ReleaseDeliveryKind.File ? url(item) : null, item.LifecycleToken)).ToArray(), release)));

    private static IResult Created(VersionedSaveResult result, string location) =>
        result is VersionedSaveResult.Saved saved
            ? Results.Created(location, new VersionedSavedResponse(saved.Id.Key, saved.Id.Version))
            : result.ToResult();

    private static async Task<IResult> Download(
        Option<IReadOnlyList<ReleaseDeliveryListing>> items, Guid itemId, HttpContext http,
        IModuleFiles files, IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var item = items.Match(() => null, found => found.FirstOrDefault(row => row.Id == itemId));
        if (item is null || item.Kind != ReleaseDeliveryKind.File || item.FileId is not { } fileId)
        {
            return Results.NotFound();
        }
        var maximumBytes = configuration.Value.MaxReleaseArchiveBytes;
        Option<IModuleFiles.FileContent> content;
        try
        {
            content = await files.OpenScoped(FanSubFileTypes.ReleaseDeliveryFiles, item.ReleaseId, fileId,
                checked((int)maximumBytes), http.RequestAborted);
        }
        catch (ContentSizeLimitExceededException)
        {
            return TooLarge(maximumBytes);
        }
        var name = item.Name.ToOption().ToSafeFileName("download", IModuleFiles.MaxFileNameLength);
        return content.Match(() => Results.NotFound(),
            file => Results.File(file.Bytes, "application/octet-stream", name));
    }

    private static IResult TooLarge(long maximumBytes) =>
        Results.Json(new ReleaseArchiveLimitResponse(maximumBytes), statusCode: StatusCodes.Status413PayloadTooLarge);
}
