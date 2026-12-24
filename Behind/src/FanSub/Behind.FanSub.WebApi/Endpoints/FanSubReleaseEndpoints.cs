using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Storage;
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

public sealed record CreateReleaseRequest(
    [property: Required] Guid WorkUnitId,
    [property: Required, MaxLength(Release.MaxLocaleLength)] string Locale,
    [property: Required(AllowEmptyStrings = true), MaxLength(Release.MaxDescriptionLength)]
    string Description);

public sealed record UpdateReleaseRequest(
    [property: Required(AllowEmptyStrings = true), MaxLength(Release.MaxDescriptionLength)]
    string Description,
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

/// <summary>Identifies the draft version to publish after its submission is approved.</summary>
public sealed record PublishReleaseRequest([property: Range(1, long.MaxValue)] long ExpectedVersion);

public sealed record DiscardReleaseDraftRequest([property: Range(1, long.MaxValue - 1)] long ExpectedVersion);

/// <summary>The configured maximum size of a materialized release archive.</summary>
public sealed record ReleaseArchiveLimitResponse(long MaxBytes);

public sealed record ReleaseResponse(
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
    WorkKind? WorkKind,
    long LifecycleToken);

public sealed record ReleasesResponse(PageResponse<ReleaseResponse> Items);

public static class FanSubReleaseEndpoints
{
    [IgnoreETag]
    public static Task<IResult> Manage(
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] Guid? workUnitId = null,
        [FromQuery] string? locale = null,
        [FromQuery] bool deleted = false) =>
        httpContext.WithManagedList(
            authorization,
            null,
            null,
            deleted,
            async query =>
            {
                var releases = await queries.ListReleases(
                    CreateListRequest(page, pageSize),
                    workUnitId.ToOption(),
                    locale.ToOption(),
                    query.State,
                    httpContext.RequestAborted,
                    includeLifecycleTokens: true);

                return Results.Json(new ReleasesResponse(
                    releases.ToPageResponse(ToResponse)));
            });

    [IgnoreETag]
    public static async Task<IResult> Create(
        CreateReleaseRequest request,
        HttpContext httpContext,
        IVersionedCommands<ReleaseDraft> commands) =>
        (await commands.Create(
            new ReleaseDraft(request.WorkUnitId, request.Locale, request.Description),
            httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> Update(
        Guid id,
        UpdateReleaseRequest request,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IVersionedCommands<ReleaseDraft> commands) =>
        await (await queries.FindRelease(id, httpContext.RequestAborted)).Match(
            () => Task.FromResult<IResult>(Results.NotFound()),
            async release => (await commands.Update(
                id,
                request.ExpectedVersion,
                new ReleaseDraft(release.WorkUnitId, release.Locale, request.Description),
                httpContext.RequestAborted)).ToResult());

    [IgnoreETag]
    public static async Task<IResult> Discard(
        Guid id,
        DiscardReleaseDraftRequest request,
        IFanSubReleaseCommands commands,
        CancellationToken cancellationToken) =>
        (await commands.Discard(id, request.ExpectedVersion, cancellationToken)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> Publish(
        Guid id,
        PublishReleaseRequest request,
        HttpContext httpContext,
        IModuleIdentity identity,
        IAuthorizationService authorization,
        IFanSubReleaseCompletionCommands commands,
        IOptionsSnapshot<FanSubConfiguration> configuration,
        CancellationToken cancellationToken)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var accountId = (await identity.UserId(httpContext)).ToNullable();
        var canModerate = accountId is not null && (await authorization.AuthorizeAsync(
            httpContext.User, null, FanSubModuleNames.ReleaseSubmissionModerationGrant)).Succeeded;
        var limits = configuration.Value;
        var result = await commands.PublishSubmitted(
            id,
            request.ExpectedVersion,
            accountId ?? Guid.Empty,
            canModerate,
            checked((int)limits.MaxPageImageBytes),
            limits.MaxReleaseArchiveBytes,
            cancellationToken);

        return result switch
        {
            VersionedSaveResult.Rejected { Reason: FanSubRejections.ReleaseArchiveTooLarge } =>
                Results.Json(new ReleaseArchiveLimitResponse(limits.MaxReleaseArchiveBytes),
                    statusCode: StatusCodes.Status413PayloadTooLarge),
            VersionedSaveResult.Rejected { Reason: FanSubRejections.ReleaseDeliveryTooLarge } =>
                Results.Json(new ReleaseArchiveLimitResponse(limits.MaxReleaseArchiveBytes),
                    statusCode: StatusCodes.Status413PayloadTooLarge),
            VersionedSaveResult.Rejected { Reason: FanSubRejections.ReleasePageTooLarge } =>
                Results.Json(new ReleasePageLimitResponse(limits.MaxPageImageBytes),
                    statusCode: StatusCodes.Status413PayloadTooLarge),
            _ => result.ToResult()
        };
    }

    [IgnoreETag]
    public static async Task<IResult> DownloadArchive(
        Guid fileId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration,
        CancellationToken cancellationToken)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var archive = await queries.FindPublishedReleaseArchive(fileId, cancellationToken);
        return await ServeArchive(archive, files, configuration, cancellationToken);
    }

    [IgnoreETag]
    public static async Task<IResult> DownloadPublishedReleaseArchive(
        Guid releaseId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration,
        CancellationToken cancellationToken)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var archive = await queries.FindPublishedReleaseArchiveForRelease(releaseId, cancellationToken);
        return await ServeArchive(archive, files, configuration, cancellationToken);
    }

    private static async Task<IResult> ServeArchive(
        Option<PublishedReleaseArchiveListing> archive,
        IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration,
        CancellationToken cancellationToken)
    {
        if (archive.IsNone())
        {
            return Results.NotFound();
        }

        var publishedArchive = archive.Match(
            () => throw new InvalidOperationException("The queried published archive disappeared."),
            value => value);
        var fileId = publishedArchive.FileId;
        var metadata = await files.GetScoped(
            FanSubFileTypes.ReleaseDownloads,
            publishedArchive.ReleaseId,
            fileId,
            cancellationToken);
        if (metadata.IsNone())
        {
            return Results.NotFound();
        }

        var fileName = metadata.Match(
            () => throw new InvalidOperationException("The queried archive metadata disappeared."),
            value => value.FileName);
        var maximumBytes = configuration.Value.MaxReleaseArchiveBytes;
        Option<IModuleFiles.FileContent> content;
        try
        {
            content = await files.OpenScoped(
                FanSubFileTypes.ReleaseDownloads,
                publishedArchive.ReleaseId,
                fileId,
                checked((int)maximumBytes),
                cancellationToken);
        }
        catch (ContentSizeLimitExceededException)
        {
            return Results.Json(
                new ReleaseArchiveLimitResponse(maximumBytes),
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        return content.Match(
            () => Results.NotFound(),
            file => Results.File(file.Bytes, file.ContentType, fileName));
    }

    private static ListRequest CreateListRequest(int? page, int? pageSize) =>
        new(
            Flipper.Create(
                page.ToOption(),
                pageSize.ToOption(),
                ManagedListExtensions.DefaultPageSize,
                ManagedListExtensions.MaxPageSize),
            None,
            None);

    private static ReleaseResponse ToResponse(ReleaseListing item) =>
        new(
            item.Id,
            item.Version,
            item.WorkUnitId,
            item.WorkUnitName,
            item.WorkId,
            item.WorkName,
            item.IntellectualPropertyId,
            item.IntellectualPropertyName,
            item.Locale,
            item.Status,
            item.Description,
            item.IsDeleted,
            item.WorkKind,
            item.LifecycleToken);
}
