using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace Behind.FanSub.WebApi.Endpoints;

/// <summary>Whether the current user has favourited a catalog entry.</summary>
public sealed record FanSubFavouriteStateResponse(bool IsFavourite);

/// <summary>A user who publicly likes an intellectual property.</summary>
public sealed record FanSubLikerResponse(Guid UserId, string DisplayName);

/// <summary>A page of users who like an intellectual property.</summary>
public sealed record FanSubLikersResponse(PageResponse<FanSubLikerResponse> Users);

public static class FanSubFavouriteEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> Get(
        string kind, Guid targetId, HttpContext http, IModuleIdentity identity, IFanSubFavourites favourites)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var userId = (await identity.UserId(http)).ToNullable();
        if (userId is null)
        {
            return Results.Unauthorized();
        }
        if (!FanSubFavouriteKinds.IsValid(kind)
            || !await favourites.IsVisible(kind, targetId, http.RequestAborted))
        {
            return Results.NotFound();
        }
        return Results.Json(new FanSubFavouriteStateResponse(
            await favourites.Has(userId.Value, kind, targetId, http.RequestAborted)));
    }

    [IgnoreETag]
    public static async Task<IResult> Add(
        string kind, Guid targetId, HttpContext http, IModuleIdentity identity, IFanSubFavourites favourites)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var userId = (await identity.UserId(http)).ToNullable();
        if (userId is null)
        {
            return Results.Unauthorized();
        }
        if (!FanSubFavouriteKinds.IsValid(kind)
            || !await favourites.IsVisible(kind, targetId, http.RequestAborted))
        {
            return Results.NotFound();
        }
        await favourites.Add(userId.Value, kind, targetId, http.RequestAborted);
        return Results.NoContent();
    }

    [IgnoreETag]
    public static async Task<IResult> Remove(
        string kind, Guid targetId, HttpContext http, IModuleIdentity identity, IFanSubFavourites favourites)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var userId = (await identity.UserId(http)).ToNullable();
        if (userId is null)
        {
            return Results.Unauthorized();
        }
        if (!FanSubFavouriteKinds.IsValid(kind))
        {
            return Results.NotFound();
        }
        await favourites.Remove(userId.Value, kind, targetId, http.RequestAborted);
        return Results.NoContent();
    }

    [IgnoreETag]
    public static async Task<IResult> ListPropertyUsers(
        Guid id,
        HttpContext http,
        IFanSubFavourites favourites,
        IModuleUsers users,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        if (!await favourites.IsVisible(FanSubFavouriteKinds.IntellectualProperty, id, http.RequestAborted))
        {
            return Results.NotFound();
        }
        var flipper = Flipper.Create(page.ToOption(), pageSize.ToOption(), 20, 50);
        var total = await favourites.CountForProperty(id, http.RequestAborted);
        var offset = (int)Math.Min(int.MaxValue, (flipper.Index - 1) * flipper.Size);
        var ids = await favourites.ListPropertyUsers(id, offset, flipper.Size, http.RequestAborted);
        var profiles = await users.Find(ids, http.RequestAborted);
        var items = ids.Select(userId => profiles.FirstOrDefault(profile => profile.Id == userId))
            .Where(profile => profile is not null)
            .Select(profile => new FanSubLikerResponse(profile!.Id, profile.DisplayName))
            .ToArray();
        return Results.Json(new FanSubLikersResponse(new PageResponse<FanSubLikerResponse>(
            total, flipper.Index, flipper.PageCount(total), flipper.Size, items)));
    }
}
