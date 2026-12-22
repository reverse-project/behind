using Behind.Common.WebApi.ContentLinks;
using Behind.Common.WebApi.Middleware;
using Behind.Core.WebApi.ContentLinks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Behind.Core.WebApi.Endpoints;

public static class ContentLinkEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> SearchTargets(
        HttpContext httpContext,
        IContentLinks links,
        [FromQuery] string? moduleKey,
        [FromQuery] string? resourceKind,
        [FromQuery] string? query,
        [FromQuery] int? limit = null)
    {
        httpContext.Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(moduleKey)
            || string.IsNullOrWhiteSpace(resourceKind)
            || string.IsNullOrWhiteSpace(query)
            || query.Length > ContentLinkService.MaxSearchLength)
        {
            return Results.BadRequest();
        }

        return Results.Json(await links.Search(
            moduleKey,
            resourceKind,
            query,
            limit ?? 20,
            httpContext.RequestAborted));
    }
}
