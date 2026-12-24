using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

public sealed record GenreRequest([property: Required, MaxLength(Genre.MaxNameLength)] string Name);

public sealed record UpdateGenreRequest(
    [property: Required, MaxLength(Genre.MaxNameLength)] string Name,
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

public sealed record GenreResponse(Guid Id, long Version, string Name, bool IsDeleted);

public sealed record GenresResponse(PageResponse<GenreResponse> Genres);

public sealed record ManagedGenreResponse(
    Guid Id,
    long Version,
    string Name,
    bool IsDeleted,
    long LifecycleToken);

public sealed record ManagedGenresResponse(PageResponse<ManagedGenreResponse> Genres);

/// <summary>A direct genre assignment to a catalog owner.</summary>
public sealed record GenreAssignmentResponse(
    Guid Id,
    long Version,
    Guid OwnerId,
    Guid GenreId,
    string GenreName,
    bool IsDeleted,
    long LifecycleToken = 0);

/// <summary>A page of direct catalog genre assignments.</summary>
public sealed record GenreAssignmentsResponse(PageResponse<GenreAssignmentResponse> Items);

public static class FanSubGenreEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> List(
        HttpContext httpContext,
        IFanSubGenreQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;

        var request = new ListRequest(
            Flipper.Create(
                page.ToOption(),
                pageSize.ToOption(),
                ManagedListExtensions.DefaultPageSize,
                ManagedListExtensions.MaxPageSize),
            None,
            None);
        var genres = await queries.ListGenres(request, DeletionState.Active, httpContext.RequestAborted);

        return Results.Json(new GenresResponse(
            genres.ToPageResponse(genre => new GenreResponse(
                genre.Id,
                genre.Version,
                genre.Name,
                genre.IsDeleted))));
    }

    [IgnoreETag]
    public static Task<IResult> Manage(
        HttpContext httpContext,
        IFanSubGenreQueries queries,
        IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] bool deleted = false) =>
        httpContext.WithManagedList(
            authorization,
            search,
            null,
            deleted,
            async query =>
            {
                var request = new ListRequest(
                    Flipper.Create(
                        page.ToOption(),
                        pageSize.ToOption(),
                        ManagedListExtensions.DefaultPageSize,
                        ManagedListExtensions.MaxPageSize),
                    query.Search,
                        None);
                var genres = await queries.ListGenres(
                    request, query.State, httpContext.RequestAborted, includeLifecycleTokens: true);

                return Results.Json(new ManagedGenresResponse(
                    genres.ToPageResponse(genre => new ManagedGenreResponse(
                        genre.Id,
                        genre.Version,
                        genre.Name,
                        genre.IsDeleted,
                        genre.LifecycleToken))));
            });

    [IgnoreETag]
    public static async Task<IResult> ListPropertyAssignments(
        Guid intellectualPropertyId,
        HttpContext httpContext,
        IFanSubGenreQueries queries,
        IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] string? letter = null,
        [FromQuery] bool deleted = false)
    {
        return await httpContext.WithManagedList(
            authorization,
            search,
            letter,
            deleted,
            async query =>
            {
                var result = await queries.ListIntellectualPropertyAssignments(
                    intellectualPropertyId,
                    AssignmentListRequest(page, pageSize, query.Search, query.Letter),
                    query.State,
                    httpContext.RequestAborted,
                    true);
                return Results.Json(new GenreAssignmentsResponse(result.ToPageResponse(ToResponse)));
            });
    }

    [IgnoreETag]
    public static async Task<IResult> ListWorkAssignments(
        Guid workId,
        HttpContext httpContext,
        IFanSubGenreQueries queries,
        IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] string? letter = null,
        [FromQuery] bool deleted = false)
    {
        return await httpContext.WithManagedList(
            authorization,
            search,
            letter,
            deleted,
            async query =>
            {
                var result = await queries.ListWorkAssignments(
                    workId,
                    AssignmentListRequest(page, pageSize, query.Search, query.Letter),
                    query.State,
                    httpContext.RequestAborted,
                    true);
                return Results.Json(new GenreAssignmentsResponse(result.ToPageResponse(ToResponse)));
            });
    }

    [IgnoreETag]
    public static async Task<IResult> ListEffectiveWorkGenres(
        Guid workId,
        HttpContext httpContext,
        IFanSubGenreQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] string? letter = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var bucket = LetterBucketExtensions.ParseLetterBucket(letter.ToOption());
        if (!string.IsNullOrWhiteSpace(letter) && bucket.IsNone())
        {
            return Results.BadRequest();
        }
        var result = await queries.ListEffectiveWorkGenres(
            workId,
            AssignmentListRequest(page, pageSize, search.ToOption().ToSearchTerm(ManagedListExtensions.MaxSearchLength), bucket),
            httpContext.RequestAborted);
        return Results.Json(new GenresResponse(result.ToPageResponse(
            genre => new GenreResponse(genre.Id, genre.Version, genre.Name, genre.IsDeleted))));
    }

    [IgnoreETag]
    public static async Task<IResult> CreatePropertyAssignment(
        Guid intellectualPropertyId,
        Guid genreId,
        HttpContext httpContext,
        IVersionedCommands<IntellectualPropertyGenreDraft> commands) =>
        (await commands.Create(
            new IntellectualPropertyGenreDraft(intellectualPropertyId, genreId),
            httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> CreateWorkAssignment(
        Guid workId,
        Guid genreId,
        HttpContext httpContext,
        IVersionedCommands<WorkGenreDraft> commands) =>
        (await commands.Create(new WorkGenreDraft(workId, genreId), httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> Create(
        GenreRequest request,
        HttpContext httpContext,
        IVersionedCommands<GenreDraft> commands) =>
        (await commands.Create(new GenreDraft(request.Name), httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> Update(
        Guid id,
        UpdateGenreRequest request,
        HttpContext httpContext,
        IVersionedCommands<GenreDraft> commands) =>
        (await commands.Update(
            id,
            request.ExpectedVersion,
            new GenreDraft(request.Name),
            httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> Delete(
        Guid id,
        HttpContext httpContext,
        IVersionedCommands<GenreDraft> commands) =>
        (await commands.Delete(id, httpContext.RequestAborted)).ToNoContentResult();

    [IgnoreETag]
    public static async Task<IResult> Restore(
        Guid id,
        HttpContext httpContext,
        IVersionedCommands<GenreDraft> commands) =>
        (await commands.Restore(id, httpContext.RequestAborted)).ToNoContentResult();

    [IgnoreETag]
    public static async Task<IResult> HardDelete(
        Guid id,
        HttpContext httpContext,
        IVersionedCommands<GenreDraft> commands) =>
        (await commands.HardDelete(id, httpContext.RequestAborted)).ToResult();

    private static ListRequest AssignmentListRequest(int? page, int? pageSize, Option<string> search, Option<string> letter) =>
        new(
            Flipper.Create(page.ToOption(), pageSize.ToOption(),
                ManagedListExtensions.DefaultPageSize, ManagedListExtensions.MaxPageSize),
            search,
            letter);

    private static GenreAssignmentResponse ToResponse(GenreAssignmentListing item) =>
        new(item.Id, item.Version, item.OwnerId, item.GenreId, item.GenreName, item.IsDeleted, item.LifecycleToken);
}
