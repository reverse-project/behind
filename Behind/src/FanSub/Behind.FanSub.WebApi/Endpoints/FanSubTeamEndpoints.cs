using System.Collections.Immutable;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using static Behind.Common.FunctionalExtensions;

namespace Behind.FanSub.WebApi.Endpoints;

[method: JsonConstructor]
public sealed record FanSubTeamRequest(
    [property: Required, MaxLength(FanSubTeam.MaxFullNameLength)] string FullName,
    [property: Required, MaxLength(FanSubTeam.MaxShortCodeLength)] string ShortCode,
    [property: Required] object Members,
    [property: MaxLength(FanSubTeam.MaxWebsiteUrlLength)] string? WebsiteUrl,
    [property: Required, MinLength(1), MaxLength(FanSubTeam.MaxDescriptionLength)] string Description,
    Guid? LogoId)
{
    public FanSubTeamRequest(
        string fullName,
        string shortCode,
        IReadOnlyList<string> members,
        string? websiteUrl,
        string description,
        Guid? logoId)
        : this(fullName, shortCode, (object)members, websiteUrl, description, logoId)
    {
    }
}

[method: JsonConstructor]
public sealed record UpdateFanSubTeamRequest(
    [property: Required, MaxLength(FanSubTeam.MaxFullNameLength)] string FullName,
    [property: Required, MaxLength(FanSubTeam.MaxShortCodeLength)] string ShortCode,
    [property: Required] object Members,
    [property: MaxLength(FanSubTeam.MaxWebsiteUrlLength)] string? WebsiteUrl,
    [property: Required, MinLength(1), MaxLength(FanSubTeam.MaxDescriptionLength)] string Description,
    Guid? LogoId,
    [property: Range(1, long.MaxValue)] long ExpectedVersion)
{
    public UpdateFanSubTeamRequest(
        string fullName,
        string shortCode,
        IReadOnlyList<string> members,
        string? websiteUrl,
        string description,
        Guid? logoId,
        long expectedVersion)
        : this(fullName, shortCode, (object)members, websiteUrl, description, logoId, expectedVersion)
    {
    }
}

public sealed record FanSubTeamResponse(
    Guid Id,
    long Version,
    string FullName,
    string ShortCode,
    ImmutableArray<string> Members,
    string? WebsiteUrl,
    string Description,
    Guid? LogoId,
    bool IsDeleted,
    long LifecycleToken,
    ImmutableArray<FanSubTeamMemberStatus>? MemberStatuses);

public sealed record FanSubTeamsResponse(PageResponse<FanSubTeamResponse> Items);

public sealed record FanSubTeamMemberRequest(
    [property: Required, MaxLength(FanSubTeam.MaxMemberNameLength)] string Name,
    string Status);

public static class FanSubTeamEndpoints
{
    [IgnoreETag]
    public static Task<IResult> Manage(
        HttpContext httpContext,
        IFanSubCatalogQueries queries,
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
                var results = await queries.ListTeams(
                    CreateListRequest(page, pageSize, query.Search),
                    query.State,
                    httpContext.RequestAborted,
                    includeLifecycleTokens: true);

                return Results.Json(new FanSubTeamsResponse(results.ToPageResponse(ToResponse)));
            });

    [IgnoreETag]
    public static async Task<IResult> Create(
        FanSubTeamRequest request,
        HttpContext httpContext,
        IVersionedCommands<FanSubTeamDraft> commands) =>
        (await commands.Create(ToDraft(request), httpContext.RequestAborted)).ToResult();

    [IgnoreETag]
    public static async Task<IResult> Update(
        Guid id,
        UpdateFanSubTeamRequest request,
        HttpContext httpContext,
        IVersionedCommands<FanSubTeamDraft> commands) =>
        (await commands.Update(
            id,
            request.ExpectedVersion,
            ToDraft(request),
            httpContext.RequestAborted)).ToResult();

    private static FanSubTeamDraft ToDraft(FanSubTeamRequest request) =>
        new(
            request.FullName,
            request.ShortCode,
            NormalizeMemberNames(request.Members),
            request.WebsiteUrl.ToOption(),
            request.Description,
            request.LogoId.ToOption(),
            NormalizeMemberStatuses(request.Members));

    private static FanSubTeamDraft ToDraft(UpdateFanSubTeamRequest request) =>
        new(
            request.FullName,
            request.ShortCode,
            NormalizeMemberNames(request.Members),
            request.WebsiteUrl.ToOption(),
            request.Description,
            request.LogoId.ToOption(),
            NormalizeMemberStatuses(request.Members));

    private static ImmutableArray<string> NormalizeMemberNames(object members)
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

    private static ImmutableArray<FanSubTeamMemberStatus> NormalizeMemberStatuses(object members)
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
            var isInactive = status.ValueKind == JsonValueKind.String
                && string.Equals(status.GetString(), nameof(FanSubTeamMemberStatus.Inactive), StringComparison.OrdinalIgnoreCase);
            if (!isInactive && status.ValueKind == JsonValueKind.Number
                && status.TryGetInt32(out var numeric))
            {
                isInactive = numeric == (int)FanSubTeamMemberStatus.Inactive;
            }
            result.Add(isInactive ? FanSubTeamMemberStatus.Inactive : FanSubTeamMemberStatus.Active);
        }
        return result.MoveToImmutable();
    }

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

    private static FanSubTeamResponse ToResponse(FanSubTeamListing item) =>
        new(
            item.Id,
            item.Version,
            item.FullName,
            item.ShortCode,
            item.Members,
            item.WebsiteUrl.ToNullable(),
            item.Description,
            item.LogoId.ToNullable(),
            item.IsDeleted,
            item.LifecycleToken,
            item.MemberStatuses);
}
