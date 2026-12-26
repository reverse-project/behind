using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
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

public sealed record FanSubTeamLogoUploadResponse(Guid Id, long Version, Guid LogoId, string Url);

public sealed record FanSubTeamLogoLimitResponse(long MaxBytes);

public static class FanSubTeamLogoEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> Upload(
        Guid id,
        HttpContext httpContext,
        [FromQuery] long expectedVersion,
        [FromQuery] string? fileName,
        IFanSubCatalogQueries queries,
        IVersionedCommands<FanSubTeamDraft> commands,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (expectedVersion < 1)
        {
            return Results.BadRequest();
        }

        var team = (await queries.FindTeam(id, httpContext.RequestAborted)).ToNullable();
        if (team is null)
        {
            return Results.NotFound();
        }
        if (team.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }

        var limits = configuration.Value;
        var maximumBytes = limits.MaxPageImageBytes;
        if (httpContext.Request.ContentLength is { } contentLength && contentLength > maximumBytes)
        {
            return Results.Json(
                new FanSubTeamLogoLimitResponse(maximumBytes),
                statusCode: StatusCodes.Status413PayloadTooLarge);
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
            return Results.Json(
                new FanSubTeamLogoLimitResponse(maximumBytes),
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

        var storedFileName = fileName.ToOption().ToSafeFileName("team-logo", IModuleFiles.MaxFileNameLength);
        if (storedFileName.Length > IModuleFiles.MaxFileNameLength)
        {
            return Results.BadRequest();
        }

        var logoId = await files.Add(
            new IModuleFiles.Upload(FanSubFileTypes.TeamLogos, storedFileName, contentType, content),
            httpContext.RequestAborted);
        if (logoId == Guid.Empty)
        {
            throw new InvalidOperationException("The team logo storage returned an empty file ID.");
        }

        var savedLogo = false;
        try
        {
            var result = await commands.Update(
                id,
                expectedVersion,
                ToDraft(team, Some(logoId)),
                httpContext.RequestAborted);
            if (result is not VersionedSaveResult.Saved saved)
            {
                return result.ToResult();
            }

            savedLogo = true;
            var url = TeamLogoUrl(id, logoId);
            return Results.Created(url, new FanSubTeamLogoUploadResponse(id, saved.Id.Version, logoId, url));
        }
        finally
        {
            if (!savedLogo)
            {
                await RemoveUncommittedLogo(files, FanSubFileTypes.TeamLogos, logoId, CancellationToken.None);
            }
        }
    }

    [IgnoreETag]
    public static async Task<IResult> Remove(
        Guid id,
        HttpContext httpContext,
        [FromQuery] long expectedVersion,
        IFanSubCatalogQueries queries,
        IVersionedCommands<FanSubTeamDraft> commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (expectedVersion < 1)
        {
            return Results.BadRequest();
        }

        var team = (await queries.FindTeam(id, httpContext.RequestAborted)).ToNullable();
        if (team is null || team.LogoId.IsNone())
        {
            return Results.NotFound();
        }
        if (team.Version != expectedVersion)
        {
            return new VersionedSaveResult.VersionConflict().ToResult();
        }

        return (await commands.Update(
            id,
            expectedVersion,
            ToDraft(team, None),
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> ManagementLogo(
        Guid id,
        Guid logoId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var team = (await queries.FindTeam(id, httpContext.RequestAborted)).ToNullable();
        if (team is null || team.LogoId.Match(() => true, currentId => currentId != logoId))
        {
            return Results.NotFound();
        }

        var image = await files.OpenScoped(
            FanSubFileTypes.TeamLogos,
            id,
            logoId,
            checked((int)configuration.Value.MaxPageImageBytes),
            httpContext.RequestAborted);
        return image.Match<IResult>(
            () => Results.NotFound(),
            content => FanSubPublicCatalogEndpoints.IsUsableImage(
                content,
                configuration.Value.MaxDecodedPagePixels)
                ? Results.File(content.Bytes, content.ContentType)
                : Results.NotFound());
    }

    internal static string TeamLogoUrl(Guid id, Guid logoId) =>
        $"/fansub/manage/teams/{id}/logos/{logoId}";

    private static FanSubTeamDraft ToDraft(FanSubTeamListing team, Option<Guid> logoId) =>
        new(team.FullName, team.ShortCode, team.Members, team.WebsiteUrl, team.Description, logoId, team.MemberStatuses);

    private static async Task RemoveUncommittedLogo(
        IModuleFiles files,
        string fileType,
        Guid logoId,
        CancellationToken cancellationToken)
    {
        if (!await files.DeleteUnscopedFile(fileType, logoId, cancellationToken)
            && await files.Exists(fileType, logoId, cancellationToken))
        {
            throw new InvalidOperationException("The rejected team logo could not be removed from VFS.");
        }
    }
}
