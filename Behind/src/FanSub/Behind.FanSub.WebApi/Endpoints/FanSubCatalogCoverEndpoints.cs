using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

/// <summary>Result of uploading a catalog cover.</summary>
public sealed record CatalogCoverImageUploadResponse(Guid Id, long Version, Guid ImageId, string Url);

/// <summary>The configured maximum size of one catalog cover image.</summary>
public sealed record CatalogCoverImageLimitResponse(long MaxBytes);

public static class FanSubCatalogCoverEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> UploadIntellectualPropertyCoverImage(
        Guid id,
        HttpContext httpContext,
        [FromQuery] long expectedVersion,
        [FromQuery] string? fileName,
        IFanSubCatalogQueries queries,
        IVersionedCommands<IntellectualPropertyDraft> commands,
        IFanSubContext context,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (expectedVersion < 1)
        {
            return Results.BadRequest();
        }

        var property = (await queries.FindIntellectualProperty(id, httpContext.RequestAborted)).ToNullable();
        if (property is null)
        {
            return Results.NotFound();
        }
        if (property.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }

        var (upload, error) = await ReadUpload(httpContext, fileName, configuration.Value);
        if (error is not null)
        {
            return error;
        }
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, httpContext.RequestAborted);
        var currentProperty = (await queries.FindIntellectualProperty(id, httpContext.RequestAborted)).ToNullable();
        if (currentProperty is null)
        {
            return Results.NotFound();
        }
        if (currentProperty.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }

        var imageId = await StoreCover(
            files,
            FanSubFileTypes.IntellectualPropertyCovers,
            id,
            upload!,
            httpContext.RequestAborted);

        var result = await commands.Update(
            id,
            expectedVersion,
            new IntellectualPropertyDraft(
                currentProperty.Name,
                currentProperty.Description,
                currentProperty.HeaderImageId is { } headerImageId ? Some(headerImageId) : None,
                Some(imageId)),
            httpContext.RequestAborted);
        if (result is not VersionedSaveResult.Saved saved)
        {
            return result.ToResult();
        }

        await transaction.CommitAsync(httpContext.RequestAborted);
        var url = IntellectualPropertyCoverUrl(id, imageId, management: true);
        return Results.Created(url, new CatalogCoverImageUploadResponse(id, saved.Id.Version, imageId, url));
    }

    [IgnoreETag]
    public static async Task<IResult> RemoveIntellectualPropertyCoverImage(
        Guid id,
        HttpContext httpContext,
        [FromQuery] long expectedVersion,
        IFanSubCatalogQueries queries,
        IVersionedCommands<IntellectualPropertyDraft> commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (expectedVersion < 1)
        {
            return Results.BadRequest();
        }
        var property = (await queries.FindIntellectualProperty(id, httpContext.RequestAborted)).ToNullable();
        if (property is null || property.CoverImageId is null)
        {
            return Results.NotFound();
        }
        if (property.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }

        return (await commands.Update(
            id,
            expectedVersion,
            new IntellectualPropertyDraft(
                property.Name,
                property.Description,
                property.HeaderImageId is { } headerImageId ? Some(headerImageId) : None),
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> UploadWorkCoverImage(
        Guid intellectualPropertyId,
        Guid id,
        HttpContext httpContext,
        [FromQuery] long expectedVersion,
        [FromQuery] string? fileName,
        IFanSubCatalogQueries queries,
        IVersionedCommands<WorkDraft> commands,
        IFanSubContext context,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (expectedVersion < 1)
        {
            return Results.BadRequest();
        }

        var work = (await queries.FindWork(id, httpContext.RequestAborted)).ToNullable();
        if (work is null || work.IntellectualPropertyId != intellectualPropertyId)
        {
            return Results.NotFound();
        }
        if (work.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }

        var (upload, error) = await ReadUpload(httpContext, fileName, configuration.Value);
        if (error is not null)
        {
            return error;
        }
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, httpContext.RequestAborted);
        var currentWork = (await queries.FindWork(id, httpContext.RequestAborted)).ToNullable();
        if (currentWork is null || currentWork.IntellectualPropertyId != intellectualPropertyId)
        {
            return Results.NotFound();
        }
        if (currentWork.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }

        var imageId = await StoreCover(
            files,
            FanSubFileTypes.WorkCovers,
            id,
            upload!,
            httpContext.RequestAborted);

        var result = await commands.Update(
            id,
            expectedVersion,
            new WorkDraft(
                currentWork.Name,
                currentWork.Description,
                currentWork.Kind,
                intellectualPropertyId,
                Some(imageId),
                currentWork.Status,
                currentWork.TranslationProgress),
            httpContext.RequestAborted);
        if (result is not VersionedSaveResult.Saved saved)
        {
            return result.ToResult();
        }

        await transaction.CommitAsync(httpContext.RequestAborted);
        var url = WorkCoverUrl(intellectualPropertyId, id, imageId, management: true);
        return Results.Created(url, new CatalogCoverImageUploadResponse(id, saved.Id.Version, imageId, url));
    }

    [IgnoreETag]
    public static async Task<IResult> RemoveWorkCoverImage(
        Guid intellectualPropertyId,
        Guid id,
        HttpContext httpContext,
        [FromQuery] long expectedVersion,
        IFanSubCatalogQueries queries,
        IVersionedCommands<WorkDraft> commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (expectedVersion < 1)
        {
            return Results.BadRequest();
        }
        var work = (await queries.FindWork(id, httpContext.RequestAborted)).ToNullable();
        if (work is null || work.IntellectualPropertyId != intellectualPropertyId || work.CoverImageId is null)
        {
            return Results.NotFound();
        }
        if (work.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }

        return (await commands.Update(
            id,
            expectedVersion,
            new WorkDraft(work.Name, work.Description, work.Kind, intellectualPropertyId,
                Status: work.Status, TranslationProgress: work.TranslationProgress),
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> UploadWorkGroupCoverImage(
        Guid workId,
        Guid id,
        HttpContext httpContext,
        [FromQuery] long expectedVersion,
        [FromQuery] string? fileName,
        IFanSubCatalogQueries queries,
        IVersionedCommands<WorkGroupDraft> commands,
        IFanSubContext context,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (expectedVersion < 1)
        {
            return Results.BadRequest();
        }
        var group = (await queries.FindWorkGroup(id, httpContext.RequestAborted)).ToNullable();
        if (group is null || group.WorkId != workId)
        {
            return Results.NotFound();
        }
        if (group.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }
        var (upload, error) = await ReadUpload(httpContext, fileName, configuration.Value);
        if (error is not null)
        {
            return error;
        }
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, httpContext.RequestAborted);
        var currentGroup = (await queries.FindWorkGroup(id, httpContext.RequestAborted)).ToNullable();
        if (currentGroup is null || currentGroup.WorkId != workId)
        {
            return Results.NotFound();
        }
        if (currentGroup.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }
        var imageId = await StoreCover(files, FanSubFileTypes.WorkGroupCovers, id, upload!, httpContext.RequestAborted);
        var result = await commands.Update(id, expectedVersion,
            new WorkGroupDraft(currentGroup.Name, currentGroup.Position, workId, currentGroup.TotalUnits, Some(imageId)),
            httpContext.RequestAborted);
        if (result is not VersionedSaveResult.Saved saved)
        {
            return result.ToResult();
        }
        await transaction.CommitAsync(httpContext.RequestAborted);
        var url = WorkGroupManagementCoverUrl(workId, id, imageId);
        return Results.Created(url, new CatalogCoverImageUploadResponse(id, saved.Id.Version, imageId, url));
    }

    [IgnoreETag]
    public static async Task<IResult> RemoveWorkGroupCoverImage(
        Guid workId,
        Guid id,
        HttpContext httpContext,
        [FromQuery] long expectedVersion,
        IFanSubCatalogQueries queries,
        IVersionedCommands<WorkGroupDraft> commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (expectedVersion < 1)
        {
            return Results.BadRequest();
        }
        var group = (await queries.FindWorkGroup(id, httpContext.RequestAborted)).ToNullable();
        if (group is null || group.WorkId != workId || group.CoverImageId is null)
        {
            return Results.NotFound();
        }
        if (group.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }
        return (await commands.Update(id, expectedVersion,
            new WorkGroupDraft(group.Name, group.Position, workId, group.TotalUnits),
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static Task<IResult> ManagementWorkGroupCoverImage(
        Guid workId,
        Guid id,
        Guid imageId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration) =>
        ServeManagementImage(httpContext, queries.FindWorkGroup(id, httpContext.RequestAborted),
            id, imageId, FanSubFileTypes.WorkGroupCovers, group => group.CoverImageId, files,
            configuration.Value, group => group.WorkId == workId);

    [IgnoreETag]
    public static async Task<IResult> PublicWorkGroupCoverImage(
        Guid intellectualPropertyId,
        Guid workId,
        Guid id,
        Guid imageId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        var group = (await queries.FindWorkGroup(id, httpContext.RequestAborted)).ToNullable();
        var work = (await queries.FindWork(workId, httpContext.RequestAborted)).ToNullable();
        if (group is null || group.WorkId != workId || group.CoverImageId != imageId
            || work is null || work.IntellectualPropertyId != intellectualPropertyId
            || (await queries.FindPublicIntellectualProperty(intellectualPropertyId, httpContext.RequestAborted)).IsNone())
        {
            return Results.NotFound();
        }
        return await ServePublicImage(httpContext, files, FanSubFileTypes.WorkGroupCovers, id, imageId, configuration.Value);
    }

    [IgnoreETag]
    public static async Task<IResult> UploadWorkUnitCoverImage(
        Guid workId,
        Guid id,
        HttpContext httpContext,
        [FromQuery] long expectedVersion,
        [FromQuery] string? fileName,
        IFanSubCatalogQueries queries,
        IVersionedCommands<WorkUnitDraft> commands,
        IFanSubContext context,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (expectedVersion < 1)
        {
            return Results.BadRequest();
        }
        var unit = (await queries.FindWorkUnit(id, httpContext.RequestAborted)).ToNullable();
        if (unit is null || unit.WorkId != workId)
        {
            return Results.NotFound();
        }
        if (unit.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }
        var (upload, error) = await ReadUpload(httpContext, fileName, configuration.Value);
        if (error is not null)
        {
            return error;
        }
        await using var transaction = await DatabaseTransactions.BeginSerializable(context, httpContext.RequestAborted);
        var currentUnit = (await queries.FindWorkUnit(id, httpContext.RequestAborted)).ToNullable();
        if (currentUnit is null || currentUnit.WorkId != workId)
        {
            return Results.NotFound();
        }
        if (currentUnit.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }
        var imageId = await StoreCover(files, FanSubFileTypes.WorkUnitCovers, id, upload!, httpContext.RequestAborted);
        var result = await commands.Update(id, expectedVersion,
            new WorkUnitDraft(
                currentUnit.Name,
                currentUnit.Position,
                workId,
                GroupId: Some(currentUnit.GroupId.ToOption()),
                IsFiller: Some(currentUnit.IsFiller),
                CoverImageId: Some(Some(imageId))),
            httpContext.RequestAborted);
        if (result is not VersionedSaveResult.Saved saved)
        {
            return result.ToResult();
        }
        await transaction.CommitAsync(httpContext.RequestAborted);
        var url = WorkUnitManagementCoverUrl(workId, id, imageId);
        return Results.Created(url, new CatalogCoverImageUploadResponse(id, saved.Id.Version, imageId, url));
    }

    [IgnoreETag]
    public static async Task<IResult> RemoveWorkUnitCoverImage(
        Guid workId,
        Guid id,
        HttpContext httpContext,
        [FromQuery] long expectedVersion,
        IFanSubCatalogQueries queries,
        IVersionedCommands<WorkUnitDraft> commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (expectedVersion < 1)
        {
            return Results.BadRequest();
        }
        var unit = (await queries.FindWorkUnit(id, httpContext.RequestAborted)).ToNullable();
        if (unit is null || unit.WorkId != workId || unit.CoverImageId is null)
        {
            return Results.NotFound();
        }
        if (unit.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }
        return (await commands.Update(id, expectedVersion,
            new WorkUnitDraft(
                unit.Name,
                unit.Position,
                workId,
                GroupId: Some(unit.GroupId.ToOption()),
                IsFiller: Some(unit.IsFiller),
                CoverImageId: Some<Option<Guid>>(None)),
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static Task<IResult> ManagementWorkUnitCoverImage(
        Guid workId,
        Guid id,
        Guid imageId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration) =>
        ServeManagementImage(httpContext, queries.FindWorkUnit(id, httpContext.RequestAborted),
            id, imageId, FanSubFileTypes.WorkUnitCovers, unit => unit.CoverImageId, files,
            configuration.Value, unit => unit.WorkId == workId);

    [IgnoreETag]
    public static async Task<IResult> PublicWorkUnitCoverImage(
        Guid intellectualPropertyId,
        Guid workId,
        Guid id,
        Guid imageId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        var unit = (await queries.FindWorkUnit(id, httpContext.RequestAborted)).ToNullable();
        var work = (await queries.FindWork(workId, httpContext.RequestAborted)).ToNullable();
        if (unit is null || unit.WorkId != workId || unit.CoverImageId != imageId
            || work is null || work.IntellectualPropertyId != intellectualPropertyId
            || (await queries.FindPublicIntellectualProperty(intellectualPropertyId, httpContext.RequestAborted)).IsNone())
        {
            return Results.NotFound();
        }
        return await ServePublicImage(httpContext, files, FanSubFileTypes.WorkUnitCovers, id, imageId, configuration.Value);
    }

    [IgnoreETag]
    public static Task<IResult> ManagementIntellectualPropertyCoverImage(
        Guid id,
        Guid imageId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration) =>
        ServeManagementImage(
            httpContext,
            queries.FindIntellectualProperty(id, httpContext.RequestAborted),
            id,
            imageId,
            FanSubFileTypes.IntellectualPropertyCovers,
            listing => listing.CoverImageId,
            files,
            configuration.Value);

    [IgnoreETag]
    public static async Task<IResult> ManagementWorkCoverImage(
        Guid intellectualPropertyId,
        Guid id,
        Guid imageId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        return await ServeManagementImage(
            httpContext,
            queries.FindWork(id, httpContext.RequestAborted),
            id,
            imageId,
            FanSubFileTypes.WorkCovers,
            listing => listing.CoverImageId,
            files,
            configuration.Value,
            listing => listing.IntellectualPropertyId == intellectualPropertyId);
    }

    [IgnoreETag]
    public static async Task<IResult> PublicIntellectualPropertyCoverImage(
        Guid id,
        Guid imageId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        var property = (await queries.FindPublicIntellectualProperty(id, httpContext.RequestAborted)).ToNullable();
        if (property?.CoverImageId != imageId)
        {
            return Results.NotFound();
        }
        return await ServePublicImage(
            httpContext,
            files,
            FanSubFileTypes.IntellectualPropertyCovers,
            id,
            imageId,
            configuration.Value);
    }

    [IgnoreETag]
    public static async Task<IResult> PublicWorkCoverImage(
        Guid intellectualPropertyId,
        Guid id,
        Guid imageId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        var work = (await queries.FindWork(id, httpContext.RequestAborted)).ToNullable();
        if (work is null
            || work.IntellectualPropertyId != intellectualPropertyId
            || work.CoverImageId != imageId
            || (await queries.FindPublicIntellectualProperty(intellectualPropertyId, httpContext.RequestAborted)).IsNone())
        {
            return Results.NotFound();
        }
        return await ServePublicImage(
            httpContext,
            files,
            FanSubFileTypes.WorkCovers,
            id,
            imageId,
            configuration.Value);
    }

    internal static string IntellectualPropertyCoverUrl(Guid id, Guid imageId, bool management = false) =>
        management
            ? $"/fansub/manage/intellectual-properties/{id}/cover-images/{imageId}"
            : $"/fansub/catalog/intellectual-properties/{id}/cover-images/{imageId}";

    internal static string WorkCoverUrl(
        Guid intellectualPropertyId,
        Guid id,
        Guid imageId,
        bool management = false) =>
        management
            ? $"/fansub/manage/intellectual-properties/{intellectualPropertyId}/works/{id}/cover-images/{imageId}"
            : $"/fansub/catalog/intellectual-properties/{intellectualPropertyId}/works/{id}/cover-images/{imageId}";

    internal static string WorkGroupCoverUrl(Guid intellectualPropertyId, Guid workId, Guid id, Guid imageId) =>
        $"/fansub/catalog/intellectual-properties/{intellectualPropertyId}/works/{workId}/groups/{id}/cover-images/{imageId}";

    internal static string WorkGroupManagementCoverUrl(Guid workId, Guid id, Guid imageId) =>
        $"/fansub/manage/works/{workId}/groups/{id}/cover-images/{imageId}";

    internal static string WorkUnitCoverUrl(Guid intellectualPropertyId, Guid workId, Guid id, Guid imageId) =>
        $"/fansub/catalog/intellectual-properties/{intellectualPropertyId}/works/{workId}/units/{id}/cover-images/{imageId}";

    internal static string WorkUnitManagementCoverUrl(Guid workId, Guid id, Guid imageId) =>
        $"/fansub/manage/works/{workId}/units/{id}/cover-images/{imageId}";

    private static async Task<(UploadContent? Upload, IResult? Error)> ReadUpload(
        HttpContext httpContext,
        string? fileName,
        FanSubConfiguration configuration)
    {
        var maximumBytes = configuration.MaxPageImageBytes;
        if (httpContext.Request.ContentLength is { } contentLength && contentLength > maximumBytes)
        {
            return (null, Results.Json(
                new CatalogCoverImageLimitResponse(maximumBytes),
                statusCode: StatusCodes.Status413PayloadTooLarge));
        }
        if (httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } requestSize)
        {
            requestSize.MaxRequestBodySize = maximumBytes;
        }

        var (content, tooLarge) = await FanSubPublicCatalogEndpoints.ReadBounded(
            httpContext.Request.Body,
            maximumBytes,
            httpContext.RequestAborted);
        if (tooLarge)
        {
            return (null, Results.Json(
                new CatalogCoverImageLimitResponse(maximumBytes),
                statusCode: StatusCodes.Status413PayloadTooLarge));
        }
        if (content is null || content.Length == 0)
        {
            return (null, Results.BadRequest());
        }

        var contentType = content.DetectImageContentType().ToNullable();
        if (contentType is null || content.ToThumbnail(int.MaxValue, configuration.MaxDecodedPagePixels).IsNone())
        {
            return (null, Results.StatusCode(StatusCodes.Status415UnsupportedMediaType));
        }

        var storedFileName = fileName.ToOption().ToSafeFileName("cover-image", IModuleFiles.MaxFileNameLength);
        if (storedFileName.Length > IModuleFiles.MaxFileNameLength)
        {
            return (null, Results.BadRequest());
        }
        return (new UploadContent(storedFileName, contentType, content), null);
    }

    private static async Task<Guid> StoreCover(
        IModuleFiles files,
        string fileType,
        Guid ownerId,
        UploadContent upload,
        CancellationToken cancellationToken)
    {
        var imageId = await files.Add(
            new IModuleFiles.Upload(fileType, upload.FileName, upload.ContentType, upload.Content),
            cancellationToken);
        await files.Attach(fileType, ownerId, [imageId], cancellationToken);
        if ((await files.GetScoped(fileType, ownerId, imageId, cancellationToken)).IsNone())
        {
            throw new InvalidOperationException("The uploaded cover is unavailable in its owner file scope.");
        }
        return imageId;
    }

    private static async Task<IResult> ServeManagementImage<TListing>(
        HttpContext httpContext,
        Task<Option<TListing>> listingTask,
        Guid ownerId,
        Guid imageId,
        string fileType,
        Func<TListing, Guid?> coverId,
        IModuleFiles files,
        FanSubConfiguration configuration,
        Func<TListing, bool>? isVisible = null)
        where TListing : class
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var listing = (await listingTask).Match<TListing?>(() => null, item => item);
        if (listing is null || coverId(listing) != imageId || (isVisible is not null && !isVisible(listing)))
        {
            return Results.NotFound();
        }
        var image = await files.OpenScoped(
            fileType,
            ownerId,
            imageId,
            checked((int)configuration.MaxPageImageBytes),
            httpContext.RequestAborted);
        return image.Match<IResult>(
            () => Results.NotFound(),
            content => FanSubPublicCatalogEndpoints.IsUsableImage(content, configuration.MaxDecodedPagePixels)
                ? Results.File(content.Bytes, content.ContentType)
                : Results.NotFound());
    }

    private static async Task<IResult> ServePublicImage(
        HttpContext httpContext,
        IModuleFiles files,
        string fileType,
        Guid ownerId,
        Guid imageId,
        FanSubConfiguration configuration)
    {
        var image = await files.OpenScoped(
            fileType,
            ownerId,
            imageId,
            checked((int)configuration.MaxPageImageBytes),
            httpContext.RequestAborted);
        return image.Match<IResult>(
            () => Results.NotFound(),
            content => FanSubPublicCatalogEndpoints.IsUsableImage(content, configuration.MaxDecodedPagePixels)
                ? httpContext.ToImmutableImage(content.ContentType, content.Bytes)
                : Results.NotFound());
    }

    private sealed record UploadContent(string FileName, string ContentType, byte[] Content);
}
