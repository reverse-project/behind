using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

/// <summary>Profile fields submitted by an authenticated user to register a translation team.</summary>
[method: JsonConstructor]
public sealed record SubmitTeamRegistrationRequest(
    [property: Required, MaxLength(FanSubTeam.MaxFullNameLength)] string FullName,
    [property: Required, MaxLength(FanSubTeam.MaxShortCodeLength)] string ShortCode,
    [property: Required] object Members,
    [property: MaxLength(FanSubTeam.MaxWebsiteUrlLength)] string? WebsiteUrl,
    [property: Required, MinLength(1), MaxLength(FanSubTeam.MaxDescriptionLength)] string Description)
{
    public SubmitTeamRegistrationRequest(
        string fullName,
        string shortCode,
        IReadOnlyList<string> members,
        string? websiteUrl,
        string description)
        : this(fullName, shortCode, (object)members, websiteUrl, description)
    {
    }
}

/// <summary>Identifies the exact team-profile version attached to a submitted registration request.</summary>
public sealed record TeamRegistrationSubmissionResponse(
    Guid TeamId,
    long TeamVersion,
    Guid RequestId,
    long RequestVersion);

/// <summary>Payload for reviewing a submitted team registration.</summary>
public sealed record ReviewTeamRegistrationRequest(
    [property: Range(1, long.MaxValue)] long ExpectedVersion,
    [property: EnumDataType(typeof(FanSubTeamRegistrationStatus))] FanSubTeamRegistrationStatus Decision,
    [property: MaxLength(FanSubTeamRegistrationRequest.MaxDecisionNoteLength)] string? Note);

/// <summary>Identifies the existing registration used to request review of the current profile.</summary>
public sealed record RequestCurrentTeamProfileReview(
    [property: Range(1, long.MaxValue)] long ExpectedVersion);

/// <summary>Represents a team registration request returned to moderators.</summary>
public sealed record TeamRegistrationResponse(
    Guid Id,
    long Version,
    Guid TeamId,
    long TeamVersion,
    string TeamFullName,
    string TeamShortCode,
    IReadOnlyList<string> TeamMembers,
    IReadOnlyList<FanSubTeamMemberStatus>? TeamMemberStatuses,
    string? TeamWebsiteUrl,
    string TeamDescription,
    Guid? TeamLogoId,
    Guid SubmittedBy,
    FanSubTeamRegistrationStatus Status,
    Guid? ReviewedBy,
    DateTimeOffset? ReviewedAt,
    string? DecisionNote);

/// <summary>A page of team registration requests returned to moderators.</summary>
public sealed record TeamRegistrationsResponse(PageResponse<TeamRegistrationResponse> Requests);

public static class FanSubTeamRegistrationEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> Submit(
        SubmitTeamRegistrationRequest request,
        HttpContext httpContext,
        [FromServices] IModuleIdentity identity,
        IFanSubTeamRegistrationCommands commands,
        CancellationToken cancellationToken)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var submitterId = (await identity.UserId(httpContext)).ToNullable();
        if (submitterId is null)
        {
            return Results.Unauthorized();
        }

        var team = new FanSubTeamDraft(
            request.FullName,
            request.ShortCode,
            NormalizeTeamMemberNames(request.Members),
            request.WebsiteUrl.ToOption(),
            request.Description,
            None,
            NormalizeTeamMemberStatuses(request.Members));
        return (await commands.Submit(team, submitterId.Value, cancellationToken)) switch
        {
            FanSubTeamRegistrationSubmissionResult.Submitted submitted =>
                Results.Ok(new TeamRegistrationSubmissionResponse(
                    submitted.Team.Key,
                    submitted.Team.Version,
                    submitted.Request.Key,
                    submitted.Request.Version)),
            FanSubTeamRegistrationSubmissionResult.Rejected rejected =>
                Results.Conflict(new VersionedConflictResponse(rejected.Reason)),
            FanSubTeamRegistrationSubmissionResult.Conflict =>
                Results.Conflict(new VersionedConflictResponse(VersionedSaveResultExtensions.VersionConflictReason)),
            _ => throw new InvalidOperationException("Submitting a team registration returned an unsupported result.")
        };
    }

    [IgnoreETag]
    public static async Task<IResult> List(
        HttpContext httpContext,
        IFanSubTeamRegistrationQueries queries,
        [FromQuery] int? page = null,
        [FromQuery] int? pageSize = null,
        [FromQuery] FanSubTeamRegistrationStatus? status = null,
        [FromQuery] string? search = null,
        CancellationToken cancellationToken = default)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var requests = await queries.List(
            CreateListRequest(page, pageSize, search),
            status.ToOption(),
            cancellationToken);
        return Results.Json(new TeamRegistrationsResponse(
            requests.ToPageResponse(ToResponse)));
    }

    [IgnoreETag]
    public static async Task<IResult> Find(
        Guid id,
        HttpContext httpContext,
        IFanSubTeamRegistrationQueries queries,
        CancellationToken cancellationToken = default)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        return (await queries.Find(id, cancellationToken))
            .Match(
                () => Results.NotFound(),
                request => Results.Json(ToResponse(request)));
    }

    [IgnoreETag]
    public static async Task<IResult> Review(
        Guid id,
        ReviewTeamRegistrationRequest request,
        HttpContext httpContext,
        [FromServices] IModuleIdentity identity,
        IFanSubTeamRegistrationCommands commands)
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

    [IgnoreETag]
    public static async Task<IResult> RequestCurrentProfileReview(
        Guid id,
        RequestCurrentTeamProfileReview request,
        HttpContext httpContext,
        [FromServices] IModuleIdentity identity,
        IFanSubTeamRegistrationCommands commands)
    {
        httpContext.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var submitterId = (await identity.UserId(httpContext)).ToNullable();
        if (submitterId is null)
        {
            return Results.Unauthorized();
        }

        return (await commands.RequestCurrentProfileReview(
            id, request.ExpectedVersion, submitterId.Value, httpContext.RequestAborted)).ToResult();
    }

    private static ImmutableArray<string> NormalizeTeamMemberNames(object members)
    {
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(members));
        var result = ImmutableArray.CreateBuilder<string>(document.RootElement.GetArrayLength());
        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.String)
            {
                result.Add(element.GetString() ?? "");
                continue;
            }
            var name = element.TryGetProperty("name", out var nameElement)
                ? nameElement.GetString()
                : element.TryGetProperty("Name", out nameElement) ? nameElement.GetString() : null;
            result.Add(name ?? "");
        }
        return result.MoveToImmutable();
    }

    private static ImmutableArray<FanSubTeamMemberStatus> NormalizeTeamMemberStatuses(object members)
    {
        using var document = JsonDocument.Parse(JsonSerializer.Serialize(members));
        var result = ImmutableArray.CreateBuilder<FanSubTeamMemberStatus>(document.RootElement.GetArrayLength());
        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.ValueKind == JsonValueKind.String)
            {
                result.Add(FanSubTeamMemberStatus.Active);
                continue;
            }
            var status = element.TryGetProperty("status", out var statusElement)
                ? statusElement
                : element.TryGetProperty("Status", out statusElement) ? statusElement : default;
            var inactive = status.ValueKind == JsonValueKind.String
                && string.Equals(status.GetString(), nameof(FanSubTeamMemberStatus.Inactive), StringComparison.OrdinalIgnoreCase);
            if (!inactive && status.ValueKind == JsonValueKind.Number && status.TryGetInt32(out var numeric))
            {
                inactive = numeric == (int)FanSubTeamMemberStatus.Inactive;
            }
            result.Add(inactive ? FanSubTeamMemberStatus.Inactive : FanSubTeamMemberStatus.Active);
        }
        return result.MoveToImmutable();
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

    private static TeamRegistrationResponse ToResponse(FanSubTeamRegistrationListing request) =>
        new(
            request.Id,
            request.Version,
            request.TeamId,
            request.TeamVersion,
            request.TeamFullName,
            request.TeamShortCode,
            request.TeamMembers,
            request.TeamMemberStatuses,
            request.TeamWebsiteUrl.ToNullable(),
            request.TeamDescription,
            request.TeamLogoId.ToNullable(),
            request.SubmittedBy,
            request.Status,
            request.ReviewedBy.ToNullable(),
            request.ReviewedAt.ToNullable(),
            request.DecisionNote.ToNullable());
}
