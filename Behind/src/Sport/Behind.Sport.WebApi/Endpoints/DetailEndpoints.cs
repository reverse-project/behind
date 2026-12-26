using Behind.Common;
using Behind.Common.WebApi.Middleware;
using Behind.Sport.Database;
using Behind.Sport.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Behind.Sport.WebApi.Endpoints;

public sealed record SeasonRefResponse(Guid Id, string Name, DateOnly? StartsOn, DateOnly? EndsOn);

public sealed record TeamSeasonResponse(
    SeasonRefResponse Season,
    IReadOnlyList<PlayerSeasonListingResponse> Players,
    IReadOnlyList<StatListingResponse> Stats);

public sealed record TeamDetailResponse(TeamListingResponse Team, IReadOnlyList<TeamSeasonResponse> Seasons);

public sealed record PlayerSeasonDetailResponse(
    SeasonRefResponse Season,
    PlayerSeasonListingResponse? Membership,
    IReadOnlyList<StatListingResponse> Stats);

public sealed record PlayerDetailResponse(
    PlayerPublicListingResponse Player,
    IReadOnlyList<PlayerSeasonDetailResponse> Seasons);

public sealed record SeasonTeamResponse(Guid Id, string Name, string? LogoUrl, int PlayerCount);

public sealed record SeasonDetailResponse(SeasonListingResponse Season, IReadOnlyList<SeasonTeamResponse> Teams);

public sealed record DisciplineDetailResponse(
    DisciplineListingResponse Discipline,
    IReadOnlyList<PositionListingResponse> Positions,
    IReadOnlyList<StatTypeListingResponse> StatTypes,
    IReadOnlyList<SeasonListingResponse> Seasons);

public sealed record LeaderboardEntryResponse(
    int Rank,
    Guid SubjectId,
    string SubjectName,
    string? SubjectFirstName,
    string? SubjectLastName,
    StatScope Scope,
    Guid? TeamId,
    string? TeamName,
    string? PictureUrl,
    string? LogoUrl,
    double Value);

public sealed record LeaderboardResponse(
    SeasonListingResponse Season,
    StatTypeListingResponse StatType,
    IReadOnlyList<LeaderboardEntryResponse> Entries);

public sealed record SeasonLeaderboardsResponse(
    SeasonListingResponse Season,
    IReadOnlyList<LeaderboardResponse> Boards);

public static class DetailEndpoints
{
    public const int DefaultLeaderboardSize = 10;
    public const int MaxLeaderboardSize = 100;

    public static Task<IResult> Discipline(Guid id, HttpContext httpContext, ISportDetailQueries queries) =>
        Found(queries.Discipline(id, httpContext.RequestAborted), static detail => detail.ToResponse());

    public static Task<IResult> Team(Guid id, HttpContext httpContext, ISportDetailQueries queries) =>
        Found(queries.Team(id, httpContext.RequestAborted), static detail => detail.ToResponse());

    public static Task<IResult> Player(Guid id, HttpContext httpContext, ISportDetailQueries queries) =>
        Found(queries.Player(id, httpContext.RequestAborted), static detail => detail.ToResponse());

    public static Task<IResult> Season(Guid id, HttpContext httpContext, ISportDetailQueries queries) =>
        Found(queries.Season(id, httpContext.RequestAborted), static detail => detail.ToResponse());

    [IgnoreETag]
    public static Task<IResult> Leaderboards(
        Guid seasonId,
        HttpContext httpContext,
        ISportDetailQueries queries,
        [FromQuery] int? limit = null) =>
        Found(
            queries.Leaderboards(seasonId, Limit(limit.ToOption()), httpContext.RequestAborted),
            static detail => detail.ToResponse());

    [IgnoreETag]
    public static Task<IResult> Leaderboard(
        Guid seasonId,
        Guid statTypeId,
        HttpContext httpContext,
        ISportDetailQueries queries,
        [FromQuery] int? limit = null) =>
        Found(
            queries.Leaderboard(seasonId, statTypeId, Limit(limit.ToOption()), httpContext.RequestAborted),
            static detail => detail.ToResponse());

    private static int Limit(Option<int> limit) =>
        Math.Clamp(limit.GetOrElse(DefaultLeaderboardSize), 1, MaxLeaderboardSize);

    private static async Task<IResult> Found<TSource, TResponse>(
        Task<Option<TSource>> detail,
        Func<TSource, TResponse> present) =>
        (await detail).Match(() => Results.NotFound(), found => Results.Json(present(found)));
}
