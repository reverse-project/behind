using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

/// <summary>Requests a link between the signed-in account and a team roster entry.</summary>
public sealed record RequestTeamMemberAccountLinkRequest(
    [property: Range(1, long.MaxValue)] long TeamVersion,
    [property: Range(0, int.MaxValue)] int MemberIndex);

/// <summary>Requests moderator-reviewed removal of a team account link.</summary>
public sealed record RemoveTeamMemberAccountLinkRequest(
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

/// <summary>Assigns an existing account to a roster entry for the current team version.</summary>
public sealed record AssignTeamMemberAccountLinkRequest
{
    [Range(1, long.MaxValue)]
    public required long TeamVersion { get; init; }

    [Range(0, int.MaxValue)]
    public required int MemberIndex { get; init; }

    [Required]
    public required Guid AccountId { get; init; }
}

/// <summary>Identifies the current team version and selected link version for immediate removal.</summary>
public sealed record RemoveManagedTeamMemberAccountLinkRequest
{
    [Range(1, long.MaxValue)]
    public required long TeamVersion { get; init; }

    [Range(1, long.MaxValue)]
    public required long ExpectedVersion { get; init; }
}

/// <summary>A public account label available for team membership assignment.</summary>
public sealed record TeamAccountChoiceResponse(Guid Id, string Label);

/// <summary>Public account labels returned by team-manager search.</summary>
public sealed record TeamAccountChoicesResponse(IReadOnlyList<TeamAccountChoiceResponse> Accounts);

/// <summary>Submits a moderator decision for a team account link.</summary>
public sealed record ReviewTeamMemberAccountLinkRequest(
    [property: Range(1, long.MaxValue)] long ExpectedVersion,
    [property: EnumDataType(typeof(FanSubTeamMemberAccountLinkDecision))]
    FanSubTeamMemberAccountLinkDecision Decision,
    [property: MaxLength(FanSubTeamMemberAccountLink.MaxDecisionNoteLength)] string? Note);

/// <summary>Represents a versioned team account link and its audit metadata.</summary>
public sealed record TeamMemberAccountLinkResponse(
    Guid Id,
    long Version,
    Guid TeamId,
    long TeamVersion,
    int MemberIndex,
    string MemberName,
    Guid AccountId,
    Guid RequestedBy,
    FanSubTeamMemberAccountLinkStatus Status,
    Guid? ReviewedBy,
    DateTimeOffset? ReviewedAt,
    string? DecisionNote,
    Guid? RemovalRequestedBy,
    DateTimeOffset? RemovalRequestedAt,
    string? AccountLabel = null);

/// <summary>A page of versioned team account links.</summary>
public sealed record TeamMemberAccountLinksResponse(
    PageResponse<TeamMemberAccountLinkResponse> Links);

public static class FanSubTeamMemberAccountLinkEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> ListForTeam(
        Guid teamId,
        HttpContext httpContext,
        IFanSubTeamMemberAccountLinkQueries queries,
        IModuleUsers users,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] FanSubTeamMemberAccountLinkStatus? status = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var links = await queries.ListForTeamManagement(
            teamId,
            CreateListRequest(page, pageSize, search),
            httpContext.RequestAborted,
            status.ToOption());
        var linkItems = links.Results.Match(
            () => Array.Empty<FanSubTeamMemberAccountLinkListing>(),
            results => results.ToArray());
        var profiles = await users.Find(
            linkItems.Select(link => link.AccountId).Distinct().ToArray(),
            httpContext.RequestAborted);
        var labels = profiles.ToDictionary(profile => profile.Id, profile => profile.DisplayName);
        return Results.Json(new TeamMemberAccountLinksResponse(
            links.ToPageResponse(link => ToResponse(
                link,
                labels.GetValueOrDefault(link.AccountId)))));
    }

    [IgnoreETag]
    public static async Task<IResult> SearchAccounts(
        HttpContext httpContext,
        IModuleUsers users,
        [FromQuery] string? query = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var normalizedQuery = query?.Trim();
        if (normalizedQuery is null || normalizedQuery.Length is < 2 or > 100)
        {
            return Results.BadRequest();
        }

        var accounts = await users.SearchPublicLabels(
            normalizedQuery,
            20,
            httpContext.RequestAborted);
        return Results.Json(new TeamAccountChoicesResponse(
            accounts.Select(account => new TeamAccountChoiceResponse(account.Id, account.Label)).ToArray()));
    }

    [IgnoreETag]
    public static async Task<IResult> AssignDirect(
        Guid teamId,
        AssignTeamMemberAccountLinkRequest request,
        HttpContext httpContext,
        [FromServices] IModuleIdentity identity,
        IModuleUsers users,
        IFanSubTeamMemberAccountLinkCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var managerId = (await identity.UserId(httpContext)).ToNullable();
        if (managerId is null)
        {
            return Results.Unauthorized();
        }

        if (request.AccountId == Guid.Empty)
        {
            return Results.BadRequest();
        }

        var accounts = await users.Find(new[] { request.AccountId }, httpContext.RequestAborted);
        if (!accounts.Any(account => account.Id == request.AccountId))
        {
            return Results.NotFound();
        }

        return (await commands.AssignDirect(
            teamId,
            request.TeamVersion,
            request.MemberIndex,
            request.AccountId,
            managerId.Value,
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> RemoveDirect(
        Guid teamId,
        Guid id,
        RemoveManagedTeamMemberAccountLinkRequest request,
        HttpContext httpContext,
        [FromServices] IModuleIdentity identity,
        IFanSubTeamMemberAccountLinkCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var managerId = (await identity.UserId(httpContext)).ToNullable();
        if (managerId is null)
        {
            return Results.Unauthorized();
        }

        return (await commands.RemoveDirect(
            teamId,
            request.TeamVersion,
            id,
            request.ExpectedVersion,
            managerId.Value,
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> Request(
        Guid teamId,
        RequestTeamMemberAccountLinkRequest request,
        HttpContext httpContext,
        [FromServices] IModuleIdentity identity,
        IFanSubTeamMemberAccountLinkCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var accountId = (await identity.UserId(httpContext)).ToNullable();
        if (accountId is null)
        {
            return Results.Unauthorized();
        }

        return (await commands.RequestLink(
            teamId,
            request.TeamVersion,
            request.MemberIndex,
            accountId.Value,
            accountId.Value,
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> RequestRemoval(
        Guid id,
        RemoveTeamMemberAccountLinkRequest request,
        HttpContext httpContext,
        [FromServices] IModuleIdentity identity,
        IFanSubTeamMemberAccountLinkCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var requesterId = (await identity.UserId(httpContext)).ToNullable();
        if (requesterId is null)
        {
            return Results.Unauthorized();
        }

        return (await commands.RequestRemoval(
            id,
            request.ExpectedVersion,
            requesterId.Value,
            httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> ListForModeration(
        HttpContext httpContext,
        IFanSubTeamMemberAccountLinkQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] FanSubTeamMemberAccountLinkStatus? status = null,
        [FromQuery] string? search = null,
        [FromQuery] Guid? teamId = null)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var links = await queries.ListForModeration(
            CreateListRequest(page, pageSize, search),
            status.ToOption(),
            httpContext.RequestAborted,
            teamId.ToOption());
        return Results.Json(new TeamMemberAccountLinksResponse(
            links.ToPageResponse(ToResponse)));
    }

    [IgnoreETag]
    public static async Task<IResult> Find(
        Guid id,
        HttpContext httpContext,
        IFanSubTeamMemberAccountLinkQueries queries)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        return (await queries.Find(id, httpContext.RequestAborted))
            .Match(
                () => Results.NotFound(),
                link => Results.Json(ToResponse(link)));
    }

    [IgnoreETag]
    public static async Task<IResult> Review(
        Guid id,
        ReviewTeamMemberAccountLinkRequest request,
        HttpContext httpContext,
        [FromServices] IModuleIdentity identity,
        IFanSubTeamMemberAccountLinkCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var reviewerId = (await identity.UserId(httpContext)).ToNullable();
        if (reviewerId is null)
        {
            return Results.Unauthorized();
        }

        return (await commands.Review(
            id,
            request.ExpectedVersion,
            reviewerId.Value,
            request.Decision,
            request.Note.ToOption(),
            httpContext.RequestAborted)).ToResult();
    }

    private static ListRequest CreateListRequest(int? page, int? pageSize, string? search) =>
        new(
            Flipper.Create(
                page.ToOption(),
                pageSize.ToOption(),
                ManagedListExtensions.DefaultPageSize,
                ManagedListExtensions.MaxPageSize),
            search.ToOption().ToSearchTerm(ManagedListExtensions.MaxSearchLength),
            None);

    private static TeamMemberAccountLinkResponse ToResponse(FanSubTeamMemberAccountLinkListing link) =>
        new(
            link.Id,
            link.Version,
            link.TeamId,
            link.TeamVersion,
            link.MemberIndex,
            link.MemberName,
            link.AccountId,
            link.RequestedBy,
            link.Status,
            link.ReviewedBy.ToNullable(),
            link.ReviewedAt.ToNullable(),
            link.DecisionNote.ToNullable(),
            link.RemovalRequestedBy.ToNullable(),
            link.RemovalRequestedAt.ToNullable());

    private static TeamMemberAccountLinkResponse ToResponse(
        FanSubTeamMemberAccountLinkListing link,
        string? accountLabel) =>
        ToResponse(link) with { AccountLabel = accountLabel };
}
