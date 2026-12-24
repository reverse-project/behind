using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

public sealed record FanSubReleaseWidgetItem(
    Guid Id,
    string IntellectualPropertyName,
    string WorkName,
    string WorkUnitName,
    string Locale,
    DateTimeOffset? CreatedAt,
    string Href);

public sealed record FanSubReleaseWidgetResponse(IReadOnlyList<FanSubReleaseWidgetItem> Items);

public static class FanSubReleaseWidgetEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> Latest(
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleCreationOrder ordering,
        [FromQuery] int? limit = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var page = Flipper.Create(
            default,
            limit.ToOption(),
            ManagedListExtensions.DefaultPageSize,
            ManagedListExtensions.MaxPageSize);
        var releases = await queries.ListLatestPublicReleases(
            ordering,
            page.Size,
            httpContext.RequestAborted);

        return Results.Json(new FanSubReleaseWidgetResponse(releases
            .Select(release => new FanSubReleaseWidgetItem(
                release.Id,
                release.IntellectualPropertyName,
                release.WorkName,
                release.WorkUnitName,
                release.Locale,
                release.CreatedAt.Match<DateTimeOffset?>(() => null, createdAt => createdAt),
                $"#/fansub/reader/{release.Id}"))
            .ToArray()));
    }
}
