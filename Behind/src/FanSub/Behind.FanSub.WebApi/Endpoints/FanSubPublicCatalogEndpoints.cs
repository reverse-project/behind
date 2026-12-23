using System.Text.Json.Serialization;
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

/// <summary>Public details for a visible intellectual property.</summary>
public sealed record PublicIntellectualPropertyResponse(
    Guid Id,
    string Name,
    string Description,
    string? HeaderImageUrl,
    string? CoverImageUrl,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Genres,
    IReadOnlyList<PublicCatalogWorkResponse> Works);

public sealed record PublicCatalogWorkResponse(
    string Name,
    string Description,
    string Kind,
    IReadOnlyList<string> Aliases,
    IReadOnlyList<string> Genres,
    IReadOnlyList<PublicCatalogWorkRelationshipResponse> Relationships,
    IReadOnlyList<PublicCatalogWorkUnitResponse> Units,
    IReadOnlyList<PublicCatalogWorkGroupResponse> Groups,
    IReadOnlyList<PublicCatalogWorkUnitResponse> UngroupedUnits,
    string Status = "Active",
    IReadOnlyList<WorkTranslationProgressResponse>? TranslationProgress = null,
    Guid Id = default,
    string? CoverImageUrl = null);

public sealed record PublicCatalogWorkGroupResponse(
    string Name,
    int Position,
    IReadOnlyList<PublicCatalogWorkUnitResponse> Units,
    Guid Id,
    int? TotalUnits = null,
    string? CoverImageUrl = null);

public sealed record PublicCatalogWorkRelationshipResponse(
    string Kind,
    string RelatedWorkName,
    string Href);

public sealed record PublicCatalogWorkUnitResponse(
    Guid Id,
    string Name,
    int Position,
    IReadOnlyList<PublicCatalogPublishedReleaseResponse> Releases,
    bool IsFiller = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CoverImageUrl = null);

public sealed record PublicCatalogPublishedReleaseResponse(string Locale, string Href);

/// <summary>A public catalog entry for an intellectual property.</summary>
public sealed record PublicCatalogItemResponse(
    Guid Id,
    string Name,
    string Description,
    string? CoverImageUrl,
    IReadOnlyList<string> Languages,
    IReadOnlyList<PublicCatalogTeamResponse> Teams);

/// <summary>A team participating in a visible published release.</summary>
public sealed record PublicCatalogTeamResponse(Guid Id, string Name, string ShortCode);

/// <summary>A page of publicly visible catalog entries.</summary>
public sealed record PublicCatalogResponse(PageResponse<PublicCatalogItemResponse> Items);

/// <summary>A published translation available from an IP page.</summary>
public sealed record PublicCatalogReleaseResponse(
    Guid Id, string WorkName, string WorkUnitName, string Locale);

/// <summary>A page of published translations.</summary>
public sealed record PublicCatalogReleasesResponse(PageResponse<PublicCatalogReleaseResponse> Items);

/// <summary>A FanSub IP header image upload result.</summary>
public sealed record IntellectualPropertyHeaderImageUploadResponse(
    Guid IntellectualPropertyId,
    long Version,
    Guid ImageId,
    string Url);

/// <summary>The configured maximum size of one IP header image.</summary>
public sealed record IntellectualPropertyHeaderImageLimitResponse(long MaxBytes);

/// <summary>A public site-widget item linking to a published intellectual property.</summary>
public sealed record FanSubHeaderWidgetItem(string Title, string Href, string ImageUrl);

/// <summary>The currently selected FanSub header-widget item, if one is eligible.</summary>
public sealed record FanSubHeaderWidgetResponse(IReadOnlyList<FanSubHeaderWidgetItem> Items);

public static class FanSubPublicCatalogEndpoints
{
    private const int WidgetCandidatePageSize = 50;

    [IgnoreETag]
    public static async Task<IResult> ListPublicReleases(
        Guid id,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] Guid? teamId = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if ((await queries.FindPublicIntellectualProperty(id, httpContext.RequestAborted)).IsNone())
        {
            return Results.NotFound();
        }

        var pagination = Flipper.Create(page.ToOption(), pageSize.ToOption(),
            ManagedListExtensions.DefaultPageSize, ManagedListExtensions.MaxPageSize);
        var result = await queries.ListPublicReleases(id, pagination, httpContext.RequestAborted, teamId.ToOption());
        return Results.Json(new PublicCatalogReleasesResponse(result.ToPageResponse(
            item => new PublicCatalogReleaseResponse(item.Id, item.WorkName, item.WorkUnitName, item.Locale))));
    }

    [IgnoreETag]
    public static async Task<IResult> ListPublicIntellectualProperties(
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] string? team = null,
        [FromQuery] string? genre = null,
        [FromQuery] string? kind = null,
        [FromQuery] string? status = null,
        [FromQuery] Guid? teamId = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var workKind = ParseFilter<WorkKind>(kind);
        var workStatus = ParseFilter<WorkStatus>(status);
        var errors = new Dictionary<string, string[]>();
        if (team?.Trim().Length > ManagedListExtensions.MaxSearchLength)
        {
            errors["team"] = [$"Team search must not exceed {ManagedListExtensions.MaxSearchLength} characters."];
        }
        if (genre?.Trim().Length > ManagedListExtensions.MaxSearchLength)
        {
            errors["genre"] = [$"Genre search must not exceed {ManagedListExtensions.MaxSearchLength} characters."];
        }
        if (!string.IsNullOrWhiteSpace(kind) && workKind.IsNone())
        {
            errors["kind"] = [$"Use a work kind name: {string.Join(", ", Enum.GetNames<WorkKind>())}."];
        }
        if (!string.IsNullOrWhiteSpace(status) && workStatus.IsNone())
        {
            errors["status"] = [$"Use a work status name: {string.Join(", ", Enum.GetNames<WorkStatus>())}."];
        }
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }
        var request = new ListRequest(
            Flipper.Create(page.ToOption(), pageSize.ToOption(),
                ManagedListExtensions.DefaultPageSize, ManagedListExtensions.MaxPageSize),
            search.ToOption().ToSearchTerm(ManagedListExtensions.MaxSearchLength),
            None);
        var filters = new PublicCatalogFilters(
            team.ToOption().ToSearchTerm(ManagedListExtensions.MaxSearchLength),
            genre.ToOption().ToSearchTerm(ManagedListExtensions.MaxSearchLength),
            workKind,
            workStatus,
            teamId.ToOption());
        var result = await queries.ListPublicIntellectualProperties(request, httpContext.RequestAborted, filters);
        var ids = result.Results.GetOrElse([]).Select(item => item.Id).ToArray();
        var cards = (await queries.ListPublicCatalogCardData(ids, httpContext.RequestAborted, teamId.ToOption()))
            .ToDictionary(card => card.IntellectualPropertyId);
        return Results.Json(new PublicCatalogResponse(result.ToPageResponse(item =>
        {
            var card = cards[item.Id];
            return new PublicCatalogItemResponse(
                item.Id,
                item.Name,
                item.Description,
                item.CoverImageId is { } imageId
                    ? FanSubCatalogCoverEndpoints.IntellectualPropertyCoverUrl(item.Id, imageId)
                    : null,
                card.Languages,
                card.Teams.Select(team => new PublicCatalogTeamResponse(team.Id, team.Name, team.ShortCode)).ToArray());
        })));
    }

    private static Option<T> ParseFilter<T>(string? value) where T : struct, Enum
    {
        var name = value?.Trim();
        return Enum.GetNames<T>().Any(item => string.Equals(item, name, StringComparison.OrdinalIgnoreCase))
               && Enum.TryParse<T>(name, true, out var result)
            ? Some(result)
            : None;
    }

    [IgnoreETag]
    public static async Task<IResult> UploadHeaderImage(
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

        var property = (await queries.FindIntellectualProperty(id, httpContext.RequestAborted))
            .ToNullable();
        if (property is null)
        {
            return Results.NotFound();
        }
        if (property.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }

        var limits = configuration.Value;
        var maximumBytes = limits.MaxPageImageBytes;
        if (httpContext.Request.ContentLength is { } contentLength && contentLength > maximumBytes)
        {
            return Results.Json(
                new IntellectualPropertyHeaderImageLimitResponse(maximumBytes),
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }

        if (httpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } requestSize)
        {
            requestSize.MaxRequestBodySize = maximumBytes;
        }

        var (content, tooLarge) = await ReadBounded(
            httpContext.Request.Body,
            maximumBytes,
            httpContext.RequestAborted);
        if (tooLarge)
        {
            return Results.Json(
                new IntellectualPropertyHeaderImageLimitResponse(maximumBytes),
                statusCode: StatusCodes.Status413PayloadTooLarge);
        }
        if (content is null || content.Length == 0)
        {
            return Results.BadRequest();
        }

        var contentType = content.DetectImageContentType().ToNullable();
        if (contentType is null || content.ToThumbnail(int.MaxValue, limits.MaxDecodedPagePixels).IsNone())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        var storedFileName = fileName.ToOption().ToSafeFileName("header-image", IModuleFiles.MaxFileNameLength);
        if (storedFileName.Length > IModuleFiles.MaxFileNameLength)
        {
            return Results.BadRequest();
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(context, httpContext.RequestAborted);
        var currentProperty = (await queries.FindIntellectualProperty(id, httpContext.RequestAborted))
            .ToNullable();
        if (currentProperty is null)
        {
            return Results.NotFound();
        }
        if (currentProperty.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }

        var imageId = await files.Add(
            new IModuleFiles.Upload(
                FanSubFileTypes.IntellectualPropertyHeaderImages,
                storedFileName,
                contentType,
                content),
            httpContext.RequestAborted);
        await files.Attach(
            FanSubFileTypes.IntellectualPropertyHeaderImages,
            id,
            [imageId],
            httpContext.RequestAborted);
        if ((await files.GetScoped(
                FanSubFileTypes.IntellectualPropertyHeaderImages,
                id,
                imageId,
                httpContext.RequestAborted)).IsNone())
        {
            throw new InvalidOperationException("The uploaded header image is unavailable in the IP file scope.");
        }

        var result = await commands.Update(
            id,
            expectedVersion,
            new IntellectualPropertyDraft(
                currentProperty.Name,
                currentProperty.Description,
                Some(imageId),
                currentProperty.CoverImageId is { } coverImageId ? Some(coverImageId) : None),
            httpContext.RequestAborted);
        if (result is not VersionedSaveResult.Saved saved)
        {
            return result.ToResult();
        }

        await transaction.CommitAsync(httpContext.RequestAborted);
        var url = HeaderImageUrl(id, imageId);
        return Results.Created(
            url,
            new IntellectualPropertyHeaderImageUploadResponse(id, saved.Id.Version, imageId, url));
    }

    [IgnoreETag]
    public static async Task<IResult> FindPublicIntellectualProperty(
        Guid id,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration,
        [FromQuery] Guid? teamId = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var catalog = (await queries.FindPublicIntellectualPropertyCatalog(id, httpContext.RequestAborted, teamId.ToOption()))
            .ToNullable();
        if (catalog is null)
        {
            return Results.NotFound();
        }
        var property = catalog.IntellectualProperty;

        string? headerImageUrl = null;
        if (property.HeaderImageId is { } imageId)
        {
            var image = await files.OpenScoped(
                FanSubFileTypes.IntellectualPropertyHeaderImages,
                id,
                imageId,
                checked((int)configuration.Value.MaxPageImageBytes),
                httpContext.RequestAborted);
            if (image.Match(
                    () => false,
                    content => IsUsableImage(content, configuration.Value.MaxDecodedPagePixels)))
            {
                headerImageUrl = HeaderImageUrl(id, imageId);
            }
        }

        string? coverImageUrl = null;
        if (property.CoverImageId is { } coverImageId)
        {
            var cover = await files.OpenScoped(
                FanSubFileTypes.IntellectualPropertyCovers,
                id,
                coverImageId,
                checked((int)configuration.Value.MaxPageImageBytes),
                httpContext.RequestAborted);
            if (cover.Match(
                    () => false,
                    content => IsUsableImage(content, configuration.Value.MaxDecodedPagePixels)))
            {
                coverImageUrl = FanSubCatalogCoverEndpoints.IntellectualPropertyCoverUrl(id, coverImageId);
            }
        }

        return Results.Json(new PublicIntellectualPropertyResponse(
            property.Id,
            property.Name,
            property.Description,
            headerImageUrl,
            coverImageUrl,
            catalog.Aliases,
            catalog.Genres,
            catalog.Works.Select(work => ToPublicCatalogWorkResponse(id, work)).ToArray()));
    }

    [IgnoreETag]
    public static async Task<IResult> HeaderImage(
        Guid id,
        Guid imageId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        var property = (await queries.FindPublicIntellectualProperty(id, httpContext.RequestAborted))
            .ToNullable();
        if (property?.HeaderImageId != imageId)
        {
            return Results.NotFound();
        }

        var image = await files.OpenScoped(
            FanSubFileTypes.IntellectualPropertyHeaderImages,
            id,
            imageId,
            checked((int)configuration.Value.MaxPageImageBytes),
            httpContext.RequestAborted);
        return image.Match<IResult>(
            () => Results.NotFound(),
            content => IsUsableImage(content, configuration.Value.MaxDecodedPagePixels)
                ? httpContext.ToImmutableImage(content.ContentType, content.Bytes)
                : Results.NotFound());
    }

    [IgnoreETag]
    public static async Task<IResult> HeaderWidget(
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var cancellationToken = httpContext.RequestAborted;
        var firstPage = await queries.ListPublicHeaderIntellectualProperties(
            new ListRequest(new Flipper(1, WidgetCandidatePageSize), None, None),
            cancellationToken);
        if (firstPage.Total == 0)
        {
            return Results.Json(new FanSubHeaderWidgetResponse([]));
        }

        var pageCount = checked((int)firstPage.PageCount);
        var firstPageIndex = Random.Shared.Next(1, pageCount + 1);
        for (var pageOffset = 0; pageOffset < pageCount; pageOffset++)
        {
            var pageIndex = (firstPageIndex + pageOffset - 1) % pageCount + 1;
            var page = pageIndex == 1
                ? firstPage
                : await queries.ListPublicHeaderIntellectualProperties(
                    new ListRequest(new Flipper(pageIndex, WidgetCandidatePageSize), None, None),
                    cancellationToken);
            var candidates = page.Results.Match(
                () => Array.Empty<IntellectualPropertyListing>(),
                rows => rows.ToArray());
            if (candidates.Length == 0)
            {
                continue;
            }

            var candidateStart = Random.Shared.Next(candidates.Length);
            for (var candidateOffset = 0; candidateOffset < candidates.Length; candidateOffset++)
            {
                var candidate = candidates[(candidateStart + candidateOffset) % candidates.Length];
                if (candidate.HeaderImageId is not { } imageId)
                {
                    continue;
                }

                var image = await files.OpenScoped(
                    FanSubFileTypes.IntellectualPropertyHeaderImages,
                    candidate.Id,
                    imageId,
                    checked((int)configuration.Value.MaxPageImageBytes),
                    cancellationToken);
                if (!image.Match(
                        () => false,
                        content => IsUsableImage(content, configuration.Value.MaxDecodedPagePixels)))
                {
                    continue;
                }

                return Results.Json(new FanSubHeaderWidgetResponse(
                [
                    new FanSubHeaderWidgetItem(
                        candidate.Name,
                        $"#/fansub/catalog/{candidate.Id}",
                        HeaderImageUrl(candidate.Id, imageId))
                ]));
            }
        }

        return Results.Json(new FanSubHeaderWidgetResponse([]));
    }

    private static string HeaderImageUrl(Guid id, Guid imageId) =>
        $"/fansub/catalog/intellectual-properties/{id}/header-images/{imageId}";

    private static PublicCatalogWorkResponse ToPublicCatalogWorkResponse(Guid propertyId, PublicCatalogWorkListing work)
    {
        var groups = work.Groups.Select(group => new PublicCatalogWorkGroupResponse(
            group.Name,
            group.Position,
            work.Units.Where(unit => unit.GroupId == group.Id)
                .Select(unit => ToPublicCatalogWorkUnitResponse(propertyId, work.Id, unit)).ToArray(),
            group.Id,
            group.TotalUnits,
            group.CoverImageId is { } groupImageId
                ? FanSubCatalogCoverEndpoints.WorkGroupCoverUrl(propertyId, work.Id, group.Id, groupImageId)
                : null)).ToArray();
        var groupIds = work.Groups.Select(group => group.Id).ToHashSet();
        return new(
            work.Name,
            work.Description,
            work.Kind.ToString(),
            work.Aliases,
            work.Genres,
            work.Relationships.Select(relationship => new PublicCatalogWorkRelationshipResponse(
                relationship.Kind.ToString(),
                relationship.RelatedWorkName,
                $"#/fansub/catalog/{relationship.RelatedIntellectualPropertyId}")).ToArray(),
            work.Units.Select(unit => ToPublicCatalogWorkUnitResponse(propertyId, work.Id, unit)).ToArray(),
            groups,
            work.Units.Where(unit => unit.GroupId is not { } id || !groupIds.Contains(id))
                .Select(unit => ToPublicCatalogWorkUnitResponse(propertyId, work.Id, unit)).ToArray(),
            work.Status.ToString(),
            FanSubCatalogEndpoints.ProgressResponse(work.TranslationProgress),
            work.Id,
            work.CoverImageId is { } imageId
                ? FanSubCatalogCoverEndpoints.WorkCoverUrl(propertyId, work.Id, imageId)
                : null);
    }

    private static PublicCatalogWorkUnitResponse ToPublicCatalogWorkUnitResponse(
        Guid propertyId,
        Guid workId,
        PublicCatalogWorkUnitListing unit) =>
        new(unit.Id, unit.Name, unit.Position, unit.Releases.Select(release => new PublicCatalogPublishedReleaseResponse(
            release.Locale,
            $"#/fansub/reader/{release.Id}")).ToArray(), unit.IsFiller,
            unit.CoverImageId is { } imageId
                ? FanSubCatalogCoverEndpoints.WorkUnitCoverUrl(propertyId, workId, unit.Id, imageId)
                : null);

    internal static bool IsUsableImage(IModuleFiles.FileContent image, long maximumPixels) =>
        image.Bytes.DetectImageContentType().Match<bool>(
            () => false,
            detectedType => string.Equals(detectedType, image.ContentType, StringComparison.OrdinalIgnoreCase)
                            && !image.Bytes.ToThumbnail(int.MaxValue, maximumPixels).IsNone());

    internal static async Task<(byte[]? Content, bool TooLarge)> ReadBounded(
        Stream body,
        long maximumBytes,
        CancellationToken cancellationToken)
    {
        using var output = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var read = await body.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                return (output.Length == 0 ? null : output.ToArray(), false);
            }

            if (output.Length + read > maximumBytes)
            {
                return (null, true);
            }
            output.Write(buffer, 0, read);
        }
    }
}
