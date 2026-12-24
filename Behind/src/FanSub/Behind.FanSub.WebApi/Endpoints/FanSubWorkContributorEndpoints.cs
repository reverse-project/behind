using System.Text.Json.Serialization;
using Behind.Common;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database.Queries;
using Microsoft.AspNetCore.Http;

namespace Behind.FanSub.WebApi.Endpoints;

/// <summary>One participating team.</summary>
public sealed record PublicWorkTeamResponse(Guid Id, string Name, string ShortCode);

/// <summary>One explicitly credited person and role.</summary>
public sealed record PublicWorkCreditResponse(
    string PersonName,
    string Position,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? AccountId);

/// <summary>Contributors to publicly visible published releases of a work.</summary>
public sealed record PublicWorkContributorsResponse(
    IReadOnlyList<PublicWorkTeamResponse> Teams,
    IReadOnlyList<PublicWorkCreditResponse> Credits);

public static class FanSubWorkContributorEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> List(
        Guid propertyId, Guid workId, HttpContext httpContext, IFanSubWorkContributorQueries queries)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var result = (await queries.Find(propertyId, workId, httpContext.RequestAborted)).ToNullable();
        return result is null
            ? Results.NotFound()
            : Results.Json(new PublicWorkContributorsResponse(
                result.Teams.Select(team => new PublicWorkTeamResponse(team.Id, team.Name, team.ShortCode)).ToArray(),
                result.Credits.Select(credit => new PublicWorkCreditResponse(
                    credit.PersonName, credit.Position, credit.AccountId)).ToArray()));
    }
}
