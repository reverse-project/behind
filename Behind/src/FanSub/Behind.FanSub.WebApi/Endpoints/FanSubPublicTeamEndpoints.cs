using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

public sealed class PublicTeamResponse(
    Guid id,
    string name,
    string shortCode,
    string description,
    string? websiteUrl,
    string? logoImageUrl,
    int releaseCount,
    int workCount,
    IReadOnlyList<string> languages)
{
    public Guid Id { get; } = id;
    public string Name { get; } = name;
    public string ShortCode { get; } = shortCode;
    public string Description { get; } = description;
    public string? WebsiteUrl { get; } = websiteUrl;
    public string? LogoImageUrl { get; } = logoImageUrl;
    public int ReleaseCount { get; } = releaseCount;
    public int WorkCount { get; } = workCount;
    public IReadOnlyList<string> Languages { get; } = languages;
}

public sealed record PublicTeamsResponse(PageResponse<PublicTeamResponse> Items);

public sealed record PublicTeamMemberResponse(
    string Name,
    string Status,
    string? ProfileUrl);

public sealed class PublicTeamProfileResponse(
    Guid id,
    string name,
    string shortCode,
    string description,
    IReadOnlyList<PublicTeamMemberResponse> members,
    string? websiteUrl,
    string? logoImageUrl,
    int releaseCount,
    int workCount,
    IReadOnlyList<string> languages)
{
    public Guid Id { get; } = id;
    public string Name { get; } = name;
    public string ShortCode { get; } = shortCode;
    public string Description { get; } = description;
    public IReadOnlyList<PublicTeamMemberResponse> Members { get; } = members;
    public string? WebsiteUrl { get; } = websiteUrl;
    public string? LogoImageUrl { get; } = logoImageUrl;
    public int ReleaseCount { get; } = releaseCount;
    public int WorkCount { get; } = workCount;
    public IReadOnlyList<string> Languages { get; } = languages;
}

public sealed record PublicCatalogFilterChoicesResponse(
    IReadOnlyList<string> Teams,
    IReadOnlyList<string> Genres,
    IReadOnlyList<PublicCatalogTeamResponse> TeamItems);

public static class FanSubPublicTeamEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> FilterChoices(HttpContext httpContext, IFanSubCatalogQueries queries)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var choices = await queries.ListPublicCatalogFilterChoices(httpContext.RequestAborted);
        return Results.Json(new PublicCatalogFilterChoicesResponse(choices.Teams, choices.Genres,
            choices.TeamItems.Select(team => new PublicCatalogTeamResponse(team.Id, team.Name, team.ShortCode)).ToArray()));
    }

    [IgnoreETag]
    public static async Task<IResult> List(
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] string? language = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (language?.Trim().Length > ManagedListExtensions.MaxSearchLength)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["language"] = [$"Language must not exceed {ManagedListExtensions.MaxSearchLength} characters."]
            });
        }
        var request = new ListRequest(
            Flipper.Create(page.ToOption(), pageSize.ToOption(),
                ManagedListExtensions.DefaultPageSize, ManagedListExtensions.MaxPageSize),
            search.ToOption().ToSearchTerm(ManagedListExtensions.MaxSearchLength),
            None);
        var result = await queries.ListPublicTeams(
            request,
            language.ToOption().ToSearchTerm(ManagedListExtensions.MaxSearchLength),
            httpContext.RequestAborted);
        var ids = result.Results.GetOrElse([]).Select(team => team.Id).ToArray();
        var statistics = (await queries.ListPublicTeamStatistics(ids, httpContext.RequestAborted))
            .ToDictionary(row => row.TeamId);
        return Results.Json(new PublicTeamsResponse(result.ToPageResponse(team =>
        {
            var stats = statistics[team.Id];
            return new PublicTeamResponse(
                team.Id, team.FullName, team.ShortCode, team.Description,
                team.WebsiteUrl.ToNullable(),
                team.LogoId.Match<string?>(() => null, id => LogoUrl(team.Id, id)),
                stats.ReleaseCount, stats.WorkCount, stats.Languages);
        })));
    }

    [IgnoreETag]
    public static async Task<IResult> Find(
        Guid id,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        IFanSubTeamMemberAccountLinkQueries memberAccountLinks)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var team = (await queries.FindPublicTeam(id, httpContext.RequestAborted)).ToNullable();
        if (team is null)
        {
            return Results.NotFound();
        }
        var accountIds = (await memberAccountLinks.ListCurrentTeamMemberAccountLinks(
                id, team.Version, httpContext.RequestAborted))
            .ToDictionary(link => link.MemberIndex, link => link.AccountId);
        var members = team.Members.Select((name, index) => new PublicTeamMemberResponse(
            name,
            team.MemberStatuses is not null && index < team.MemberStatuses.Value.Length
                ? team.MemberStatuses.Value[index].ToString()
                : nameof(FanSubTeamMemberStatus.Active),
            accountIds.TryGetValue(index, out var accountId) ? UserProfileUrl(accountId) : null)).ToArray();
        var statistics = (await queries.ListPublicTeamStatistics([id], httpContext.RequestAborted)).Single();
        return Results.Json(new PublicTeamProfileResponse(
            team.Id,
            team.FullName,
            team.ShortCode,
            team.Description,
            members,
            team.WebsiteUrl.ToNullable(),
            team.LogoId.Match<string?>(() => null, logoId => LogoUrl(team.Id, logoId)),
            statistics.ReleaseCount,
            statistics.WorkCount,
            statistics.Languages));
    }

    [IgnoreETag]
    public static async Task<IResult> Logo(
        Guid id,
        Guid logoId,
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
        [FromServices] IModuleFiles files,
        IOptionsSnapshot<FanSubConfiguration> configuration)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var team = (await queries.FindPublicTeam(id, httpContext.RequestAborted)).ToNullable();
        if (team is null || team.LogoId.Match(() => true, currentId => currentId != logoId))
        {
            return Results.NotFound();
        }
        var image = await files.OpenScoped(
            FanSubFileTypes.TeamLogos, id, logoId,
            checked((int)configuration.Value.MaxPageImageBytes), httpContext.RequestAborted);
        return image.Match<IResult>(
            () => Results.NotFound(),
            content => FanSubPublicCatalogEndpoints.IsUsableImage(content, configuration.Value.MaxDecodedPagePixels)
                ? Results.File(content.Bytes, content.ContentType)
                : Results.NotFound());
    }

    internal static string LogoUrl(Guid id, Guid logoId) => $"/fansub/catalog/teams/{id}/logos/{logoId}";

    private static string UserProfileUrl(Guid id) => $"#/user/{id}";
}
