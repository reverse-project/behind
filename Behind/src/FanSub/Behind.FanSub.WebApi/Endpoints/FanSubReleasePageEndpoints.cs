using System.ComponentModel.DataAnnotations;
using System.IO.Compression;
using System.Buffers.Binary;
using System.Text.Json;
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
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

/// <summary>One page in the current draft release.</summary>
public sealed record ReleasePageResponse(
    Guid Id,
    long Version,
    Guid ReleaseId,
    long ReleaseVersion,
    Guid ImageId,
    string FileName,
    int Position,
    long LifecycleToken = 0);

/// <summary>The ordered pages in a current draft release.</summary>
public sealed record ReleasePagesResponse(IReadOnlyList<ReleasePageResponse> Pages);

/// <summary>Information about a successfully uploaded draft page.</summary>
public sealed record ReleasePageUploadResponse(
    Guid Id,
    long Version,
    Guid ImageId,
    string FileName,
    int Position);

/// <summary>The configured maximum size of one release page image.</summary>
public sealed record ReleasePageLimitResponse(long MaxBytes);

public sealed record ReleasePagePreviewUrlResponse(string ImageUrl, DateTimeOffset ExpiresAt);

/// <summary>Limits applied while reading and expanding a release page archive.</summary>
public sealed record ReleasePageImportLimitResponse(
    long MaxArchiveBytes,
    long MaxExpandedBytes,
    long MaxPageBytes,
    int MaxPages);

/// <summary>One draft page and the version observed by the reordering editor.</summary>
public sealed record ReorderReleasePageRequest(
    [property: Required] Guid Id,
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

/// <summary>The requested complete page order with every observed page version.</summary>
public sealed record ReorderReleasePagesRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion,
    [property: Required] IReadOnlyList<ReorderReleasePageRequest>? Pages);

/// <summary>Legacy page order payload retained for existing editor clients.</summary>
public sealed record ReorderLegacyReleasePagesRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion,
    [property: Required] IReadOnlyList<Guid>? PageIds);

/// <summary>Identifies the current draft release version for a page restore.</summary>
public sealed record ReleasePageMutationRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion);

/// <summary>Legacy draft-page delete payload retained for existing editor clients.</summary>
public sealed record ReleasePageLegacyDeleteRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion);

/// <summary>Identifies the exact draft release and page versions for deletion.</summary>
public sealed record ReleasePageDeleteRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion,
    [property: Range(1, long.MaxValue)] long ExpectedPageVersion);

public sealed record ReleasePageObservedLifecycleRequest(
    [property: Range(1, long.MaxValue)] long ReleaseVersion,
    [property: Range(1, long.MaxValue)] long ExpectedPageVersion,
    [property: Range(0, long.MaxValue)] long ExpectedLifecycleToken);

/// <summary>A page image and its position in the currently published release.</summary>
public sealed record ReaderPageResponse(Guid Id, string FileName, int Position, string ImageUrl);

/// <summary>Published release metadata and the ordered pages available to the reader.</summary>
public sealed record ReaderReleaseResponse(
    Guid Id,
    long Version,
    Guid WorkUnitId,
    string WorkUnitName,
    Guid WorkId,
    string WorkName,
    Guid IntellectualPropertyId,
    string IntellectualPropertyName,
    string Locale,
    string Description,
    IReadOnlyList<ReaderPageResponse> Pages);

public static class FanSubReleasePageEndpoints
{
    private const string DraftPreviewPurpose = "Behind.FanSub.DraftPagePreview";
    private const string ContentLocaleItemKey = "X-Content-Locale";
    private static readonly TimeSpan DraftPreviewLifetime = TimeSpan.FromSeconds(60);

    private sealed record DraftPreviewToken(
        Guid ReleaseId,
        long ReleaseVersion,
        Guid PageId,
        Guid ImageId,
        Option<string> ContentLocale,
        DateTimeOffset ExpiresAt);

    [IgnoreETag]
    public static async Task<IResult> Upload(
        Guid teamId,
        Guid releaseId,
        HttpContext httpContext,
        [FromQuery] long releaseVersion,
        [FromQuery] string? fileName,
        [FromServices] IModuleIdentity identity,
        IFanSubReleasePageCommands commands,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;

        if (releaseVersion < 1)
        {
            return Results.BadRequest();
        }

        var maximumBytes = configuration.Value.MaxPageImageBytes;
        var contentLength = httpContext.Request.ContentLength;
        if (contentLength is not null && contentLength > maximumBytes)
        {
            return TooLarge(maximumBytes);
        }

        var accountId = (await identity.UserId(httpContext)).ToNullable();
        if (accountId is null)
        {
            return Results.Unauthorized();
        }

        if (httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is
            { IsReadOnly: false } requestSize)
        {
            requestSize.MaxRequestBodySize = maximumBytes;
        }

        var (content, tooLarge) = await ReadBounded(
            httpContext.Request.Body,
            maximumBytes,
            httpContext.RequestAborted);
        if (tooLarge)
        {
            return TooLarge(maximumBytes);
        }
        if (content is null)
        {
            return Results.BadRequest();
        }

        var storedFileName = fileName.ToOption().ToSafeFileName("page", IModuleFiles.MaxFileNameLength);
        if (storedFileName.Length > IModuleFiles.MaxFileNameLength)
        {
            return Results.BadRequest();
        }

        var result = await commands.Upload(
            releaseId,
            releaseVersion,
            teamId,
            accountId.Value,
            storedFileName,
            content,
            maximumBytes,
            configuration.Value.MaxDecodedPagePixels,
            httpContext.RequestAborted);

        return result switch
        {
            ReleasePageUploadResult.Saved saved => Results.Created(
                $"/fansub/manage/releases/{releaseId}/pages/{saved.Page.Id}?releaseVersion={releaseVersion}",
                new ReleasePageUploadResponse(
                    saved.Page.Id,
                    saved.Page.Version,
                    saved.Page.ImageId,
                    saved.Page.FileName,
                    saved.Page.Position)),
            ReleasePageUploadResult.Failed
            {
                Result: VersionedSaveResult.Rejected { Reason: FanSubRejections.InvalidReleasePageImage }
            } => Results.StatusCode(StatusCodes.Status415UnsupportedMediaType),
            ReleasePageUploadResult.Failed failed => failed.Result.ToResult(),
            _ => throw new InvalidOperationException("Unknown release page upload result.")
        };
    }

    [IgnoreETag]
    public static async Task<IResult> ImportZip(
        Guid teamId,
        Guid releaseId,
        HttpContext httpContext,
        [FromQuery] long releaseVersion,
        [FromServices] IModuleIdentity identity,
        IFanSubReleasePageCommands commands,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (releaseVersion < 1)
        {
            return Results.BadRequest();
        }

        var limits = configuration.Value;
        if (httpContext.Request.ContentLength is { } contentLength
            && contentLength > limits.MaxReleaseImportBytes)
        {
            return TooLargeImport(limits);
        }

        var accountId = (await identity.UserId(httpContext)).ToNullable();
        if (accountId is null)
        {
            return Results.Unauthorized();
        }

        if (httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is
            { IsReadOnly: false } requestSize)
        {
            requestSize.MaxRequestBodySize = limits.MaxReleaseImportBytes;
        }

        var (archiveBytes, tooLarge) = await ReadBounded(
            httpContext.Request.Body,
            limits.MaxReleaseImportBytes,
            httpContext.RequestAborted);
        if (tooLarge)
        {
            return TooLargeImport(limits);
        }
        if (archiveBytes is null)
        {
            return Results.BadRequest();
        }

        var archiveResult = await ReadArchive(
            archiveBytes,
            limits,
            httpContext.RequestAborted);
        switch (archiveResult)
        {
            case ArchiveReadResult.Invalid:
                return Results.BadRequest();
            case ArchiveReadResult.Unsupported:
                return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
            case ArchiveReadResult.TooLarge:
                return TooLargeImport(limits);
            case ArchiveReadResult.Imported imported:
            {
                var result = await commands.Import(
                    releaseId,
                    releaseVersion,
                    teamId,
                    accountId.Value,
                    imported.Pages,
                    limits.MaxPageImageBytes,
                    limits.MaxReleaseImportExpandedBytes,
                    limits.MaxReleaseImportPages,
                    limits.MaxDecodedPagePixels,
                    httpContext.RequestAborted);

                return result switch
                {
                    ReleasePageImportResult.Saved saved => Results.Created(
                        $"/fansub/manage/releases/{releaseId}/pages?releaseVersion={releaseVersion}",
                        new ReleasePagesResponse(saved.Pages.Select(ToResponse).ToArray())),
                    ReleasePageImportResult.Failed
                    {
                        Result: VersionedSaveResult.Rejected
                        {
                            Reason: FanSubRejections.InvalidReleasePageImage
                        }
                    } => Results.StatusCode(StatusCodes.Status415UnsupportedMediaType),
                    ReleasePageImportResult.Failed failed => failed.Result.ToResult(),
                    _ => throw new InvalidOperationException("Unknown release page import result.")
                };
            }
            default:
                throw new InvalidOperationException("Unknown release page archive result.");
        }
    }

    [IgnoreETag]
    public static async Task<IResult> Reorder(
        Guid releaseId,
        HttpContext httpContext,
        [FromBody] ReorderReleasePagesRequest? request,
        IFanSubReleasePageCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (request is null
            || request.ReleaseVersion < 1
            || request.Pages is null
            || request.Pages.Any(page => page is null || page.Id == Guid.Empty || page.ExpectedVersion < 1)
            || request.Pages.Select(page => page.Id).Distinct().Count() != request.Pages.Count)
        {
            return Results.BadRequest();
        }

        var result = await commands.Reorder(
            releaseId,
            request.ReleaseVersion,
            request.Pages.Select(page => new ReleasePageOrderItem(page.Id, page.ExpectedVersion)).ToArray(),
            httpContext.RequestAborted);
        return result is VersionedSaveResult.Saved
            ? Results.NoContent()
            : result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> ReorderLegacy(
        Guid releaseId,
        HttpContext httpContext,
        [FromBody] ReorderLegacyReleasePagesRequest? request,
        IFanSubReleasePageCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (request is null
            || request.ReleaseVersion < 1
            || request.PageIds is null
            || request.PageIds.Any(pageId => pageId == Guid.Empty)
            || request.PageIds.Distinct().Count() != request.PageIds.Count)
        {
            return Results.BadRequest();
        }

        var result = await commands.ReorderLegacy(
            releaseId,
            request.ReleaseVersion,
            request.PageIds,
            httpContext.RequestAborted);
        return result is VersionedSaveResult.Saved
            ? Results.NoContent()
            : result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> ListDraft(
        Guid releaseId,
        HttpContext httpContext,
        IFanSubReleasePageQueries queries,
        IAuthorizationService authorization,
        [FromQuery] long releaseVersion,
        [FromQuery] bool deleted = false)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (releaseVersion < 1)
        {
            return Results.BadRequest();
        }

        return await httpContext.WithDeletionState(authorization, deleted, async state =>
        {
            var pages = await queries.ListDraft(releaseId, releaseVersion, httpContext.RequestAborted, state);
            return pages.Match(
                () => Results.NotFound(),
                items => Results.Json(new ReleasePagesResponse(items.Select(ToResponse).ToArray())));
        });
    }

    [IgnoreETag]
    public static async Task<IResult> PreviewDraftPage(
        Guid releaseId,
        Guid pageId,
        HttpContext httpContext,
        IFanSubReleasePageQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration,
        [FromQuery] long releaseVersion)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (releaseVersion < 1)
        {
            return Results.BadRequest();
        }

        var page = await queries.FindDraftPage(
            releaseId,
            releaseVersion,
            pageId,
            httpContext.RequestAborted);
        if (page.IsNone())
        {
            return Results.NotFound();
        }

        var foundPage = page.Match(
            () => throw new InvalidOperationException("The queried release page disappeared."),
            value => value);
        return await OpenPageImage(releaseId, foundPage.ImageId, httpContext, files, configuration);
    }

    [IgnoreETag]
    public static async Task<IResult> CreateDraftPreviewUrl(
        Guid releaseId,
        Guid pageId,
        HttpContext httpContext,
        IFanSubReleasePageQueries queries,
        [FromServices] IModuleFiles files,
        [FromServices] IDataProtectionProvider protectionProvider,
        [FromServices] TimeProvider timeProvider,
        [FromQuery] long releaseVersion)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (releaseVersion < 1)
        {
            return Results.BadRequest();
        }

        var page = await queries.FindDraftPage(
            releaseId,
            releaseVersion,
            pageId,
            httpContext.RequestAborted);
        if (page.IsNone())
        {
            return Results.NotFound();
        }

        var foundPage = page.Match(
            () => throw new InvalidOperationException("The queried release page disappeared."),
            value => value);
        var contentLocale = await queries.FindDraftContentLocale(
            releaseId,
            releaseVersion,
            httpContext.RequestAborted);
        if (contentLocale.IsNone())
        {
            return Results.NotFound();
        }

        var effectiveLocale = contentLocale.Match(
            () => throw new InvalidOperationException("The queried draft content locale disappeared."),
            value => value);

        var metadata = await files.GetScoped(
            FanSubFileTypes.ReleasePages,
            releaseId,
            foundPage.ImageId,
            httpContext.RequestAborted);
        if (metadata.IsNone())
        {
            return Results.NotFound();
        }

        var expiresAt = timeProvider.GetUtcNow().Add(DraftPreviewLifetime);
        var token = JsonSerializer.Serialize(new DraftPreviewToken(
            releaseId,
            releaseVersion,
            pageId,
            foundPage.ImageId,
            effectiveLocale,
            expiresAt));
        var protectedToken = protectionProvider.CreateProtector(DraftPreviewPurpose).Protect(token);
        var localeQuery = effectiveLocale.Match(
            () => string.Empty,
            value => $"?contentLocale={Uri.EscapeDataString(value)}");
        var imageUrl = $"{httpContext.Request.PathBase}/fansub/pages/draft-preview/{Uri.EscapeDataString(protectedToken)}{localeQuery}";
        return Results.Json(new ReleasePagePreviewUrlResponse(imageUrl, expiresAt));
    }

    [IgnoreETag]
    public static async Task<IResult> PreviewDraftPageWithToken(
        string token,
        HttpContext httpContext,
        IFanSubReleasePageQueries queries,
        [FromServices] IModuleFiles files,
        [FromServices] IDataProtectionProvider protectionProvider,
        [FromServices] TimeProvider timeProvider,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        httpContext.Response.Headers["Referrer-Policy"] = "no-referrer";
        var preview = Try(() => JsonSerializer.Deserialize<DraftPreviewToken>(
                protectionProvider.CreateProtector(DraftPreviewPurpose).Unprotect(token)))
            .Run()
            .Match<Option<DraftPreviewToken>>(
                _ => None,
                value => value.ToOption()
                    .Where(ticket => ticket.ReleaseId != Guid.Empty
                                     && ticket.ReleaseVersion > 0
                                     && ticket.PageId != Guid.Empty
                                     && ticket.ImageId != Guid.Empty
                                     && ticket.ExpiresAt > timeProvider.GetUtcNow()));
        if (preview.IsNone())
        {
            return Results.NotFound();
        }

        var ticket = preview.Match(
            () => throw new InvalidOperationException("The protected draft preview token disappeared."),
            value => value);
        var contentLocale = httpContext.Items.TryGetValue(ContentLocaleItemKey, out var locale)
            ? locale as string
            : null;
        var ticketLocale = ticket.ContentLocale.Match<string?>(() => null, value => value);
        if (contentLocale != ticketLocale)
        {
            return Results.NotFound();
        }

        var page = await queries.FindDraftPage(
            ticket.ReleaseId,
            ticket.ReleaseVersion,
            ticket.PageId,
            httpContext.RequestAborted);
        if (page.IsNone())
        {
            return Results.NotFound();
        }

        var foundPage = page.Match(
            () => throw new InvalidOperationException("The queried release page disappeared."),
            value => value);
        if (foundPage.ImageId != ticket.ImageId)
        {
            return Results.NotFound();
        }

        return await OpenPageImage(ticket.ReleaseId, ticket.ImageId, httpContext, files, configuration);
    }

    [IgnoreETag]
    public static async Task<IResult> FindPublishedRelease(
        Guid releaseId,
        HttpContext httpContext,
        IFanSubReleasePageQueries queries)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var release = await queries.FindPublishedRelease(releaseId, httpContext.RequestAborted);
        return release.Match(
            () => Results.NotFound(),
            value => Results.Json(ToReaderResponse(value)));
    }

    [IgnoreETag]
    public static async Task<IResult> PreviewPublishedPage(
        Guid pageId,
        HttpContext httpContext,
        IFanSubReleasePageQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var page = await queries.FindPublishedPage(pageId, httpContext.RequestAborted);
        if (page.IsNone())
        {
            return Results.NotFound();
        }

        var foundPage = page.Match(
            () => throw new InvalidOperationException("The queried published page disappeared."),
            value => value);
        var maximumBytes = configuration.Value.MaxPageImageBytes;
        Option<IModuleFiles.FileContent> image;
        try
        {
            image = await files.OpenScoped(
                FanSubFileTypes.ReleasePages,
                foundPage.ReleaseId,
                foundPage.ImageId,
                checked((int)maximumBytes),
                httpContext.RequestAborted);
        }
        catch (ContentSizeLimitExceededException)
        {
            return TooLarge(maximumBytes);
        }

        return image.Match(
            () => Results.NotFound(),
            content => Results.File(content.Bytes, content.ContentType));
    }

    [IgnoreETag]
    public static async Task<IResult> DeleteDraftPage(
        Guid releaseId,
        Guid pageId,
        HttpContext httpContext,
        [FromBody] ReleasePageDeleteRequest? request,
        IFanSubReleasePageCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (request is null || request.ReleaseVersion < 1 || request.ExpectedPageVersion < 1)
        {
            return Results.BadRequest();
        }

        var result = await commands.DeleteDraftPage(
            releaseId,
            request.ReleaseVersion,
            pageId,
            request.ExpectedPageVersion,
            httpContext.RequestAborted);
        return result is VersionedSaveResult.Saved
            ? Results.NoContent()
            : result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> DeleteDraftPageObserved(
        Guid releaseId,
        Guid pageId,
        HttpContext httpContext,
        [FromBody] ReleasePageObservedLifecycleRequest? request,
        IFanSubReleasePageCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (request is null)
        {
            return Results.BadRequest();
        }

        var result = await commands.DeleteDraftPageObserved(
            releaseId,
            request.ReleaseVersion,
            pageId,
            request.ExpectedPageVersion,
            request.ExpectedLifecycleToken,
            httpContext.RequestAborted);
        return result is VersionedSaveResult.Saved
            ? Results.NoContent()
            : result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> DeleteDraftPageLegacy(
        Guid releaseId,
        Guid pageId,
        HttpContext httpContext,
        [FromBody] ReleasePageLegacyDeleteRequest? request,
        IFanSubReleasePageCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (request is null || request.ReleaseVersion < 1)
        {
            return Results.BadRequest();
        }

        var result = await commands.DeleteDraftPageLegacy(
            releaseId,
            request.ReleaseVersion,
            pageId,
            httpContext.RequestAborted);
        return result is VersionedSaveResult.Saved
            ? Results.NoContent()
            : result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> RestoreDraftPage(
        Guid releaseId,
        Guid pageId,
        HttpContext httpContext,
        [FromBody] ReleasePageMutationRequest? request,
        IFanSubReleasePageCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (request is null || request.ReleaseVersion < 1)
        {
            return Results.BadRequest();
        }

        var result = await commands.RestoreDraftPage(
            releaseId,
            request.ReleaseVersion,
            pageId,
            httpContext.RequestAborted);
        return result is VersionedSaveResult.Saved
            ? Results.NoContent()
            : result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> RestoreDraftPageObserved(
        Guid releaseId,
        Guid pageId,
        HttpContext httpContext,
        [FromBody] ReleasePageObservedLifecycleRequest? request,
        IFanSubReleasePageCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (request is null)
        {
            return Results.BadRequest();
        }

        var result = await commands.RestoreDraftPageObserved(
            releaseId,
            request.ReleaseVersion,
            pageId,
            request.ExpectedPageVersion,
            request.ExpectedLifecycleToken,
            httpContext.RequestAborted);
        return result is VersionedSaveResult.Saved
            ? Results.NoContent()
            : result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> HardDeletePage(
        Guid releaseId,
        Guid pageId,
        HttpContext httpContext,
        IFanSubReleasePageCommands commands) =>
        (await commands.HardDeletePage(releaseId, pageId, httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> HardDeletePageObserved(
        Guid releaseId,
        Guid pageId,
        HttpContext httpContext,
        [FromBody] ReleasePageObservedLifecycleRequest? request,
        IFanSubReleasePageCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (request is null)
        {
            return Results.BadRequest();
        }

        return (await commands.HardDeletePageObserved(
            releaseId,
            request.ReleaseVersion,
            pageId,
            request.ExpectedPageVersion,
            request.ExpectedLifecycleToken,
            httpContext.RequestAborted)).ToResult();
    }

    internal static async Task<(byte[]? Content, bool TooLarge)> ReadBounded(
        Stream source,
        long maximumBytes,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        var readBuffer = new byte[81920];
        long totalBytes = 0;

        while (true)
        {
            var read = await source.ReadAsync(readBuffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            totalBytes += read;
            if (totalBytes > maximumBytes)
            {
                return (null, true);
            }

            await buffer.WriteAsync(readBuffer.AsMemory(0, read), cancellationToken);
        }

        return totalBytes == 0 ? (null, false) : (buffer.ToArray(), false);
    }

    private static async Task<ArchiveReadResult> ReadArchive(
        byte[] archiveBytes,
        FanSubConfiguration limits,
        CancellationToken cancellationToken)
    {
        // ZipArchive materializes its central directory before callers can inspect its entry count.
        var directoryResult = ValidateArchiveDirectory(archiveBytes, limits.MaxReleaseImportPages);
        if (directoryResult == ArchiveDirectoryResult.TooManyEntries)
        {
            return new ArchiveReadResult.TooLarge();
        }
        if (directoryResult == ArchiveDirectoryResult.Invalid)
        {
            return new ArchiveReadResult.Invalid();
        }

        try
        {
            using var archiveStream = new MemoryStream(archiveBytes, writable: false);
            using var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read);
            var pages = new List<ReleasePageImportFile>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long expandedBytes = 0;

            foreach (var entry in archive.Entries)
            {
                if (entry.FullName.EndsWith("/", StringComparison.Ordinal))
                {
                    continue;
                }

                if (entry.Name.Length == 0)
                {
                    return new ArchiveReadResult.Invalid();
                }

                if (pages.Count >= limits.MaxReleaseImportPages
                    || entry.Length > limits.MaxPageImageBytes
                    || entry.Length > limits.MaxReleaseImportExpandedBytes - expandedBytes)
                {
                    return new ArchiveReadResult.TooLarge();
                }

                if (entry.Length <= 0)
                {
                    return new ArchiveReadResult.Unsupported();
                }

                var expectedContentType = ContentTypeForExtension(Path.GetExtension(entry.Name));
                if (expectedContentType is null)
                {
                    return new ArchiveReadResult.Unsupported();
                }

                var fileName = entry.Name.ToOption().ToSafeFileName("page", IModuleFiles.MaxFileNameLength);
                if (!names.Add(fileName))
                {
                    return new ArchiveReadResult.Invalid();
                }

                Stream entryStream;
                try
                {
                    entryStream = entry.Open();
                }
                catch (NotSupportedException)
                {
                    return new ArchiveReadResult.Unsupported();
                }

                await using (entryStream)
                {
                    var maximumEntryBytes = Math.Min(
                        limits.MaxPageImageBytes,
                        limits.MaxReleaseImportExpandedBytes - expandedBytes);
                    var (content, tooLarge) = await ReadBounded(
                        entryStream,
                        maximumEntryBytes,
                        cancellationToken);
                    if (tooLarge)
                    {
                        return new ArchiveReadResult.TooLarge();
                    }
                    if (content is null)
                    {
                        return new ArchiveReadResult.Unsupported();
                    }

                    var actualContentType = content.DetectImageContentType().Match(
                        () => (string?)null,
                        detected => detected);
                    if (!string.Equals(actualContentType, expectedContentType, StringComparison.Ordinal))
                    {
                        return new ArchiveReadResult.Unsupported();
                    }

                    expandedBytes += content.LongLength;
                    pages.Add(new ReleasePageImportFile(fileName, content));
                }
            }

            return pages.Count == 0
                ? new ArchiveReadResult.Invalid()
                : new ArchiveReadResult.Imported(pages);
        }
        catch (InvalidDataException)
        {
            return new ArchiveReadResult.Invalid();
        }
    }

    private static ArchiveDirectoryResult ValidateArchiveDirectory(byte[] archiveBytes, int maximumEntries)
    {
        const uint endOfCentralDirectorySignature = 0x06054b50;
        const uint centralDirectorySignature = 0x02014b50;
        const int endOfCentralDirectoryLength = 22;
        var data = archiveBytes.AsSpan();
        if (data.Length < endOfCentralDirectoryLength)
        {
            return ArchiveDirectoryResult.Invalid;
        }

        var searchStart = Math.Max(0, data.Length - endOfCentralDirectoryLength - ushort.MaxValue);
        var endOfCentralDirectory = -1;
        for (var index = data.Length - endOfCentralDirectoryLength; index >= searchStart; index--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(index, 4)) != endOfCentralDirectorySignature)
            {
                continue;
            }

            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(index + 20, 2));
            if (index + endOfCentralDirectoryLength + commentLength == data.Length)
            {
                endOfCentralDirectory = index;
                break;
            }
        }

        if (endOfCentralDirectory < 0
            || BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(endOfCentralDirectory + 4, 2)) != 0
            || BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(endOfCentralDirectory + 6, 2)) != 0)
        {
            return ArchiveDirectoryResult.Invalid;
        }

        var entriesOnDisk = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(endOfCentralDirectory + 8, 2));
        var totalEntries = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(endOfCentralDirectory + 10, 2));
        if (entriesOnDisk != totalEntries)
        {
            return ArchiveDirectoryResult.Invalid;
        }
        if (totalEntries > maximumEntries || totalEntries == ushort.MaxValue)
        {
            return ArchiveDirectoryResult.TooManyEntries;
        }

        var centralDirectorySize = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(endOfCentralDirectory + 12, 4));
        var centralDirectoryOffset = BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(endOfCentralDirectory + 16, 4));
        if (centralDirectorySize == uint.MaxValue || centralDirectoryOffset == uint.MaxValue)
        {
            return ArchiveDirectoryResult.Invalid;
        }

        var centralDirectoryEnd = (long)centralDirectoryOffset + centralDirectorySize;
        if (centralDirectoryEnd > endOfCentralDirectory || centralDirectoryEnd > data.Length)
        {
            return ArchiveDirectoryResult.Invalid;
        }

        var centralDirectoryIndex = (int)centralDirectoryOffset;
        var centralDirectoryLimit = (int)centralDirectoryEnd;
        var actualEntryCount = 0;
        while (centralDirectoryIndex < centralDirectoryLimit)
        {
            if (centralDirectoryIndex + 46 > centralDirectoryLimit
                || BinaryPrimitives.ReadUInt32LittleEndian(data.Slice(centralDirectoryIndex, 4))
                != centralDirectorySignature)
            {
                return ArchiveDirectoryResult.Invalid;
            }

            var fileNameLength = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(centralDirectoryIndex + 28, 2));
            var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(centralDirectoryIndex + 30, 2));
            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(centralDirectoryIndex + 32, 2));
            var entryLength = 46L + fileNameLength + extraLength + commentLength;
            if (centralDirectoryIndex + entryLength > centralDirectoryLimit)
            {
                return ArchiveDirectoryResult.Invalid;
            }

            actualEntryCount++;
            if (actualEntryCount > maximumEntries)
            {
                return ArchiveDirectoryResult.TooManyEntries;
            }

            centralDirectoryIndex += (int)entryLength;
        }

        return centralDirectoryIndex == centralDirectoryLimit && actualEntryCount == totalEntries
            ? ArchiveDirectoryResult.Valid
            : ArchiveDirectoryResult.Invalid;
    }

    private static string? ContentTypeForExtension(string extension) =>
        extension.ToLowerInvariant() switch
        {
            ".png" => "image/png",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".webp" => "image/webp",
            _ => null
        };

    private static IResult TooLarge(long maximumBytes) =>
        Results.Json(new ReleasePageLimitResponse(maximumBytes), statusCode: StatusCodes.Status413PayloadTooLarge);

    private static async Task<IResult> OpenPageImage(
        Guid releaseId,
        Guid imageId,
        HttpContext httpContext,
        IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        var maximumBytes = configuration.Value.MaxPageImageBytes;
        Option<IModuleFiles.FileContent> image;
        try
        {
            image = await files.OpenScoped(
                FanSubFileTypes.ReleasePages,
                releaseId,
                imageId,
                checked((int)maximumBytes),
                httpContext.RequestAborted);
        }
        catch (ContentSizeLimitExceededException)
        {
            return TooLarge(maximumBytes);
        }

        return image.Match(
            () => Results.NotFound(),
            content => Results.File(content.Bytes, content.ContentType));
    }

    private static IResult TooLargeImport(FanSubConfiguration limits) =>
        Results.Json(
            new ReleasePageImportLimitResponse(
                limits.MaxReleaseImportBytes,
                limits.MaxReleaseImportExpandedBytes,
                limits.MaxPageImageBytes,
                limits.MaxReleaseImportPages),
            statusCode: StatusCodes.Status413PayloadTooLarge);

    private static ReleasePageResponse ToResponse(ReleasePageListing page) =>
        new(
            page.Id,
            page.Version,
            page.ReleaseId,
            page.ReleaseVersion,
            page.ImageId,
            page.FileName,
            page.Position,
            page.LifecycleToken);

    private static ReaderReleaseResponse ToReaderResponse(PublishedReleasePageSet release) =>
        new(
            release.Release.Id,
            release.Release.Version,
            release.Release.WorkUnitId,
            release.Release.WorkUnitName,
            release.Release.WorkId,
            release.Release.WorkName,
            release.Release.IntellectualPropertyId,
            release.Release.IntellectualPropertyName,
            release.Release.Locale,
            release.Release.Description,
            release.Pages.Select(page => new ReaderPageResponse(
                page.Id,
                page.FileName,
                page.Position,
                $"/fansub/pages/images/{page.Id:D}")).ToArray());

    private abstract record ArchiveReadResult
    {
        public sealed record Imported(IReadOnlyList<ReleasePageImportFile> Pages) : ArchiveReadResult;
        public sealed record Invalid : ArchiveReadResult;
        public sealed record Unsupported : ArchiveReadResult;
        public sealed record TooLarge : ArchiveReadResult;
    }

    private enum ArchiveDirectoryResult
    {
        Valid,
        Invalid,
        TooManyEntries
    }
}
