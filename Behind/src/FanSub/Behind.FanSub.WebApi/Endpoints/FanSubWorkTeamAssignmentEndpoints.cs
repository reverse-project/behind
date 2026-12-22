using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

/// <summary>Assigns an active team profile to a work.</summary>
public sealed record AssignWorkTeamRequest(
    Guid TeamId,
    [property: Range(1, long.MaxValue)] long ExpectedTeamVersion);

/// <summary>Removes a team assignment using the observed assignment version.</summary>
public sealed record RemoveWorkTeamAssignmentRequest(
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

/// <summary>A team currently assigned to a work.</summary>
public sealed record WorkTeamAssignmentResponse(
    Guid Id,
    long Version,
    Guid WorkId,
    Guid TeamId,
    long TeamVersion,
    string TeamFullName,
    string TeamShortCode,
    bool TeamIsDeleted);

/// <summary>Teams available for assignment to a work.</summary>
public sealed record WorkTeamChoicesResponse(PageResponse<WorkTeamChoiceResponse> Items);

/// <summary>A current team profile that can be assigned to a work.</summary>
public sealed record WorkTeamChoiceResponse(Guid Id, long Version, string FullName, string ShortCode);

/// <summary>Teams currently assigned to a work.</summary>
public sealed record WorkTeamAssignmentsResponse(PageResponse<WorkTeamAssignmentResponse> Items);

public static class FanSubWorkTeamAssignmentEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> List(
        Guid workId,
        HttpContext httpContext,
        IFanSubCatalogQueries catalog,
        IFanSubWorkTeamAssignmentQueries assignments,
        IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null,
        [FromQuery] string? teamStatus = null)
    {
        var normalizedStatus = teamStatus?.Trim().ToLowerInvariant();
        if (normalizedStatus is not (null or "" or "all" or "active" or "inactive"))
        {
            return Results.BadRequest();
        }

        Option<bool> deletedTeam = normalizedStatus switch
        {
            "active" => Some(false),
            "inactive" => Some(true),
            _ => None
        };
        return await httpContext.WithManagedList(
            authorization,
            search,
            null,
            false,
            async query =>
            {
                if ((await catalog.FindWork(workId, httpContext.RequestAborted)).IsNone())
                {
                    return Results.NotFound();
                }

                var results = await assignments.ListForWork(
                    workId,
                    CreateListRequest(page, pageSize, query.Search),
                    deletedTeam,
                    httpContext.RequestAborted);
                return Results.Json(new WorkTeamAssignmentsResponse(
                    results.ToPageResponse(ToResponse)));
            });
    }

    [IgnoreETag]
    public static Task<IResult> TeamChoices(
        Guid workId,
        HttpContext httpContext,
        IFanSubCatalogQueries catalog,
        IAuthorizationService authorization,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] string? search = null) =>
        httpContext.WithManagedList(
            authorization,
            search,
            null,
            false,
            async query =>
            {
                if ((await catalog.FindWork(workId, httpContext.RequestAborted)).IsNone())
                {
                    return Results.NotFound();
                }

                var results = await catalog.ListTeams(
                    CreateListRequest(page, pageSize, query.Search),
                    cancellationToken: httpContext.RequestAborted);
                return Results.Json(new WorkTeamChoicesResponse(
                    results.ToPageResponse(ToChoiceResponse)));
            });

    [IgnoreETag]
    public static async Task<IResult> Assign(
        Guid workId,
        AssignWorkTeamRequest request,
        HttpContext httpContext,
        IFanSubWorkTeamAssignmentCommands commands) =>
        (await commands.Assign(
            workId,
            request.TeamId,
            request.ExpectedTeamVersion,
            httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> Remove(
        Guid workId,
        Guid assignmentId,
        RemoveWorkTeamAssignmentRequest request,
        HttpContext httpContext,
        IFanSubWorkTeamAssignmentCommands commands) =>
        (await commands.Remove(
            workId,
            assignmentId,
            request.ExpectedVersion,
            httpContext.RequestAborted)).ToResult();

    private static ListRequest CreateListRequest(
        int? page,
        int? pageSize,
        Option<string> search) =>
        new(
            Flipper.Create(
                page.ToOption(),
                pageSize.ToOption(),
                ManagedListExtensions.DefaultPageSize,
                ManagedListExtensions.MaxPageSize),
            search,
            None);

    private static WorkTeamAssignmentResponse ToResponse(WorkTeamAssignmentListing item) =>
        new(
            item.Id,
            item.Version,
            item.WorkId,
            item.TeamId,
            item.TeamVersion,
            item.TeamFullName,
            item.TeamShortCode,
            item.TeamIsDeleted);

    private static WorkTeamChoiceResponse ToChoiceResponse(FanSubTeamListing item) =>
        new(item.Id, item.Version, item.FullName, item.ShortCode);
}
