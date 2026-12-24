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
        IVersionedCommands<FanSubTeamDraft> commands)
    {
        if (!FanSubTeamMemberParser.TryParse(request.Members, out var members, out var statuses))
        {
            return FanSubTeamMemberParser.ValidationProblem();
        }

        return (await commands.Create(ToDraft(request, members, statuses), httpContext.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> Update(
        Guid id,
        UpdateFanSubTeamRequest request,
        HttpContext httpContext,
        IVersionedCommands<FanSubTeamDraft> commands)
    {
        if (!FanSubTeamMemberParser.TryParse(request.Members, out var members, out var statuses))
        {
            return FanSubTeamMemberParser.ValidationProblem();
        }

        return (await commands.Update(
            id,
            request.ExpectedVersion,
            ToDraft(request, members, statuses),
            httpContext.RequestAborted)).ToResult();
    }

    private static FanSubTeamDraft ToDraft(
        FanSubTeamRequest request,
        ImmutableArray<string> members,
        ImmutableArray<FanSubTeamMemberStatus> statuses) =>
        new(
            request.FullName,
            request.ShortCode,
            members,
            request.WebsiteUrl.ToOption(),
            request.Description,
            request.LogoId.ToOption(),
            statuses);

    private static FanSubTeamDraft ToDraft(
        UpdateFanSubTeamRequest request,
        ImmutableArray<string> members,
        ImmutableArray<FanSubTeamMemberStatus> statuses) =>
        new(
            request.FullName,
            request.ShortCode,
            members,
            request.WebsiteUrl.ToOption(),
            request.Description,
            request.LogoId.ToOption(),
            statuses);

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

internal static class FanSubTeamMemberParser
{
    internal static bool TryParse(
        object? value,
        out ImmutableArray<string> names,
        out ImmutableArray<FanSubTeamMemberStatus> statuses)
    {
        var members = JsonSerializer.SerializeToElement(value);
        if (members.ValueKind != JsonValueKind.Array)
        {
            names = [];
            statuses = [];
            return false;
        }

        var parsedNames = ImmutableArray.CreateBuilder<string>(members.GetArrayLength());
        var parsedStatuses = ImmutableArray.CreateBuilder<FanSubTeamMemberStatus>(members.GetArrayLength());
        foreach (var member in members.EnumerateArray())
        {
            if (member.ValueKind == JsonValueKind.String)
            {
                parsedNames.Add(member.GetString() ?? "");
                parsedStatuses.Add(FanSubTeamMemberStatus.Active);
                continue;
            }

            if (member.ValueKind != JsonValueKind.Object
                || !TryGetStringProperty(member, "name", "Name", out var name))
            {
                names = [];
                statuses = [];
                return false;
            }

            parsedNames.Add(name);
            var status = GetProperty(member, "status", "Status");
            var isInactive = status.ValueKind == JsonValueKind.String
                && string.Equals(status.GetString(), nameof(FanSubTeamMemberStatus.Inactive), StringComparison.OrdinalIgnoreCase);
            if (!isInactive && status.ValueKind == JsonValueKind.Number && status.TryGetInt32(out var numeric))
            {
                isInactive = numeric == (int)FanSubTeamMemberStatus.Inactive;
            }

            parsedStatuses.Add(isInactive ? FanSubTeamMemberStatus.Inactive : FanSubTeamMemberStatus.Active);
        }

        names = parsedNames.MoveToImmutable();
        statuses = parsedStatuses.MoveToImmutable();
        return true;
    }

    internal static IResult ValidationProblem() =>
        Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["members"] = ["Members must be an array of strings or objects with a string name."]
        });

    private static bool TryGetStringProperty(JsonElement element, string propertyName, string alternateName, out string value)
    {
        var property = GetProperty(element, propertyName, alternateName);
        if (property.ValueKind == JsonValueKind.String)
        {
            value = property.GetString() ?? "";
            return true;
        }

        value = "";
        return false;
    }

    private static JsonElement GetProperty(JsonElement element, string propertyName, string alternateName) =>
        element.TryGetProperty(propertyName, out var property)
            ? property
            : element.TryGetProperty(alternateName, out property) ? property : default;
}
