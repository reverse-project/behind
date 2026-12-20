using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Infrastructure.Localization;
using Behind.Common.WebApi.Middleware;
using Behind.Sport.Database;
using Behind.Sport.Domain;
using Behind.Sport.Domain.BusinessLogicAdapters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Behind.Sport.WebApi.Endpoints;

public sealed record DisciplineRequest(
    [property: Required, MaxLength(Discipline.MaxNameLength)] string Name,
    [property: Required, MaxLength(Discipline.MaxSlugLength), RegularExpression(DisciplineRequest.SlugPattern)] string Slug)
    : ContentLocaleDraft
{
    public const string SlugPattern = "^[a-z0-9]+(-[a-z0-9]+)*$";
}

public sealed record PositionRequest(
    Guid DisciplineId,
    [property: Required, MaxLength(Position.MaxNameLength)] string Name,
    [property: Required, MaxLength(Position.MaxAbbreviationLength)] string Abbreviation,
    int SortOrder);

public sealed record StatTypeRequest(
    Guid DisciplineId,
    [property: Required, MaxLength(StatType.MaxNameLength)] string Name,
    [property: Required, MaxLength(StatType.MaxAbbreviationLength)] string Abbreviation,
    StatScope Scope,
    bool HigherIsBetter);

public sealed record SeasonRequest(
    Guid DisciplineId,
    [property: Required, MaxLength(Season.MaxNameLength)] string Name,
    DateOnly? StartsOn,
    DateOnly? EndsOn);

public sealed record TeamRequest(
    Guid DisciplineId,
    [property: Required, MaxLength(Team.MaxNameLength)] string Name,
    [property: MaxLength(Team.MaxShortNameLength)] string? ShortName,
    [property: MaxLength(Team.MaxCityLength)] string? City,
    [property: MaxLength(Team.MaxCountryLength)] string? Country,
    [property: Range(Team.MinFoundedYear, Team.MaxFoundedYear)] int? FoundedYear,
    [property: MaxLength(Team.MaxDescriptionLength)] string? Description,
    Guid? LogoId);

public sealed record PlayerRequest(
    Guid DisciplineId,
    [property: Required, MaxLength(Player.MaxNameLength)] string FirstName,
    [property: Required, MaxLength(Player.MaxNameLength)] string LastName,
    DateOnly? BirthDate,
    [property: MaxLength(Player.MaxNationalityLength)] string? Nationality,
    Guid? PositionId,
    [property: Range(Player.MinHeightCm, Player.MaxHeightCm)] int? HeightCm,
    [property: Range(Player.MinWeightKg, Player.MaxWeightKg)] int? WeightKg,
    Side? DominantSide,
    [property: MaxLength(Player.MaxBiographyLength)] string? Biography);

public sealed record PlayerSeasonRequest(
    Guid PlayerId,
    Guid SeasonId,
    Guid TeamId,
    [property: Range(PlayerSeason.MinShirtNumber, PlayerSeason.MaxShirtNumber)] int? ShirtNumber,
    Guid? PictureId);

public sealed record StatRequest(
    Guid SeasonId,
    Guid StatTypeId,
    Guid SubjectId,
    [property: Range(-Stat.MaxValue, Stat.MaxValue)] double Value);

public sealed record SportListQuery(
    [FromQuery] int? Page = null,
    [FromQuery] int? PageSize = null,
    [FromQuery] string? Search = null,
    [FromQuery] string? Letter = null,
    [FromQuery] bool Deleted = false,
    [FromQuery] Guid? Discipline = null,
    [FromQuery] Guid? Season = null,
    [FromQuery] Guid? Team = null,
    [FromQuery] Guid? Player = null,
    [FromQuery] Guid? Position = null,
    [FromQuery] Guid? StatType = null,
    [FromQuery] StatScope? Scope = null)
{
    public SportFilter ToFilter() =>
        new(
            Discipline.ToOption(),
            Season.ToOption(),
            Team.ToOption(),
            Player.ToOption(),
            Position.ToOption(),
            StatType.ToOption(),
            Scope.ToOption());
}

public sealed record SportListResponse<TListing>(PageResponse<TListing> Page, IReadOnlyList<string> Letters);

public sealed record DisciplineListingResponse(Guid Id, string Name, string Slug, bool IsDeleted);

public sealed record PositionListingResponse(
    Guid Id,
    Guid DisciplineId,
    string DisciplineName,
    string Name,
    string Abbreviation,
    int SortOrder,
    bool IsDeleted);

public sealed record StatTypeListingResponse(
    Guid Id,
    Guid DisciplineId,
    string DisciplineName,
    string Name,
    string Abbreviation,
    StatScope Scope,
    bool HigherIsBetter,
    bool IsDeleted);

public sealed record SeasonListingResponse(
    Guid Id,
    Guid DisciplineId,
    string DisciplineName,
    string Name,
    DateOnly? StartsOn,
    DateOnly? EndsOn,
    bool IsDeleted);

public sealed record TeamListingResponse(
    Guid Id,
    Guid DisciplineId,
    string DisciplineName,
    string Name,
    string? ShortName,
    string? City,
    string? Country,
    int? FoundedYear,
    string? Description,
    Guid? LogoId,
    bool IsDeleted)
{
    public string? LogoUrl => LogoId is { } logo ? SportFileTypes.TeamImage(logo) : null;
}

public sealed record PlayerListingResponse(
    Guid Id,
    Guid DisciplineId,
    string DisciplineName,
    string FirstName,
    string LastName,
    DateOnly? BirthDate,
    int? Age,
    string? Nationality,
    Guid? PositionId,
    string? PositionName,
    int? HeightCm,
    int? WeightKg,
    Side? DominantSide,
    string? Biography,
    Guid? TeamId,
    string? TeamName,
    string? PictureUrl,
    bool IsDeleted)
{
    public string Name => $"{FirstName} {LastName}";
}

public sealed record PlayerPublicListingResponse(
    Guid Id,
    Guid DisciplineId,
    string DisciplineName,
    string FirstName,
    string LastName,
    int? Age,
    string? Nationality,
    Guid? PositionId,
    string? PositionName,
    int? HeightCm,
    int? WeightKg,
    Side? DominantSide,
    string? Biography,
    Guid? TeamId,
    string? TeamName,
    string? PictureUrl,
    bool IsDeleted)
{
    public string Name => $"{FirstName} {LastName}";
}

public sealed record PlayerSeasonListingResponse(
    Guid Id,
    Guid PlayerId,
    string PlayerName,
    string PlayerFirstName,
    string PlayerLastName,
    Guid? PositionId,
    string? PositionName,
    Guid SeasonId,
    string SeasonName,
    Guid TeamId,
    string TeamName,
    int? ShirtNumber,
    Guid? PictureId,
    bool IsDeleted)
{
    public string? PictureUrl => PictureId is { } picture ? SportFileTypes.PlayerImage(picture) : null;
}

public sealed record StatListingResponse(
    Guid Id,
    Guid SeasonId,
    string SeasonName,
    Guid StatTypeId,
    string StatTypeName,
    string StatTypeAbbreviation,
    StatScope Scope,
    Guid SubjectId,
    string SubjectName,
    string? SubjectFirstName,
    string? SubjectLastName,
    double Value,
    bool IsDeleted);

public static class ResourceEndpoints
{
    public const int DefaultPageSize = ManagedListExtensions.DefaultPageSize;
    public const int MaxPageSize = ManagedListExtensions.MaxPageSize;

    [IgnoreETag]
    public static Task<IResult> List<TListing, TResponse>(
        HttpContext httpContext,
        IListingQueries<TListing> queries,
        IAuthorizationService authorization,
        [AsParameters] SportListQuery query,
        Func<TListing, TResponse> present) =>
        Page(httpContext, queries, authorization, query, false, present);

    [IgnoreETag]
    public static Task<IResult> ListPlayers(
        HttpContext httpContext,
        IListingQueries<PlayerListing> queries,
        IAuthorizationService authorization,
        [AsParameters] SportListQuery query) =>
        Page<PlayerListing, PlayerPublicListingResponse>(
            httpContext,
            queries,
            authorization,
            query,
            false,
            static listing => listing.ToPublicResponse());

    [IgnoreETag]
    public static Task<IResult> Manage<TListing, TResponse>(
        HttpContext httpContext,
        IListingQueries<TListing> queries,
        IAuthorizationService authorization,
        [AsParameters] SportListQuery query,
        Func<TListing, TResponse> present) =>
        Page<TListing, TResponse>(
            httpContext,
            queries,
            authorization,
            query,
            query.Deleted,
            present);

    [IgnoreETag]
    public static async Task<IResult> Create<TRequest, TDraft>(
        TRequest request,
        HttpContext httpContext,
        IVersionedCommands<TDraft> commands,
        Func<TRequest, TDraft> toDraft,
        ISportContext? context,
        LocaleCatalog? locales)
        where TDraft : IDraft<TDraft> =>
        request is ContentLocaleDraft selection && !await selection.SelectContentLocale(
            (context?.Context as IContentLocaleStore).ToOption(), locales.ToOption(), httpContext.RequestAborted)
            ? Results.BadRequest()
            : (await commands.Create(toDraft(request).Normalized(), httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> Update<TRequest, TDraft>(
        Guid id,
        TRequest request,
        HttpContext httpContext,
        IVersionedCommands<TDraft> commands,
        Func<TRequest, TDraft> toDraft,
        ISportContext? context,
        LocaleCatalog? locales)
        where TDraft : IDraft<TDraft> =>
        request is ContentLocaleDraft selection && !await selection.SelectContentLocale(
            (context?.Context as IContentLocaleStore).ToOption(), locales.ToOption(), httpContext.RequestAborted)
            ? Results.BadRequest()
            : (await commands.Update(id, toDraft(request).Normalized(), httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> Delete<TDraft>(
        Guid id,
        HttpContext httpContext,
        IVersionedCommands<TDraft> commands) =>
        (await commands.Delete(id, httpContext.RequestAborted)).ToNoContentResult();

    [IgnoreETag]
    public static async Task<IResult> Restore<TDraft>(
        Guid id,
        HttpContext httpContext,
        IVersionedCommands<TDraft> commands) =>
        (await commands.Restore(id, httpContext.RequestAborted)).ToNoContentResult();

    [IgnoreETag]
    public static async Task<IResult> HardDelete<TDraft>(
        Guid id,
        HttpContext httpContext,
        IVersionedCommands<TDraft> commands) =>
        (await commands.HardDelete(id, httpContext.RequestAborted)).ToResult();

    private static Task<IResult> Page<TListing, TResponse>(
        HttpContext httpContext,
        IListingQueries<TListing> queries,
        IAuthorizationService authorization,
        SportListQuery query,
        bool deleted,
        Func<TListing, TResponse> present) =>
        httpContext.WithManagedList(
            authorization,
            query.Search,
            query.Letter,
            deleted,
            async managed =>
            {
                var request = new SportListRequest(
                    new ListRequest(
                        Flipper.Create(query.Page.ToOption(), query.PageSize.ToOption(), DefaultPageSize, MaxPageSize),
                        managed.Search,
                        managed.Letter),
                    managed.State,
                    query.ToFilter());

                var page = await queries.List(request, httpContext.RequestAborted);
                var letters = await queries.GetLetters(request, httpContext.RequestAborted);

                return Results.Json(new SportListResponse<TResponse>(page.ToPageResponse(present), letters));
            });
}
