using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Filters;
using Behind.Common.WebApi.Middleware;
using Behind.Core.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Common.Configuration;
using Behind.Core.Domain;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Endpoints;

public sealed record ContentRestrictionSaveRequest(
    [property: Required, MaxLength(200)] string EntityType,
    Guid EntityId,
    [property: Range(0, ContentAgePolicy.MaximumAge)] int MinimumAge);

public static partial class ContentRestrictionEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> Browse(
        string entityType,
        HttpContext httpContext,
        AbstractCoreContext context,
        int? page = null,
        string? search = null)
    {
        var type = context.RestrictedContentTypes.SingleOrDefault(type => type.Name == entityType);
        if (type is null || search?.Length > 200)
        {
            return Results.BadRequest();
        }

        httpContext.Response.Headers.CacheControl = "no-store";
        return Results.Json(await context.BrowseContentItems(
            type, Flipper.Create(page.ToOption(), 20, 20, 20), search, httpContext.RequestAborted));
    }

    [IgnoreETag]
    public static async Task<IResult> List(
        HttpContext httpContext,
        AbstractCoreContext context,
        IOptionsMonitor<ContentRestrictionsConfiguration> configuration,
        IEnumerable<IAuditLabelSource> labelSources,
        bool deleted = false)
    {
        using var scope = context.SoftDelete.IncludeDeleted(deleted);
        var state = deleted ? DeletionState.Deleted : DeletionState.Active;
        var rows = await context.ContentRestrictions
            .InDeletionState(context, AbstractCoreContext.DeletionRecorded, state)
            .LatestOf(context.ContentRestrictions)
            .Select(item => new
            {
                Id = EF.Property<Guid>(item, VersionedColumns.Key),
                item.EntityType,
                EntityId = EF.Property<Guid>(item, ContentRestrictionConfiguration.EntityIdProperty),
                item.MinimumAge
            })
            .ToListAsync(httpContext.RequestAborted);
        var labels = await context.ResolveAuditLabelsAsync(
            rows.Select(item => item.EntityId).ToArray(), labelSources, httpContext.RequestAborted);
        return Results.Json(new
        {
            Enabled = configuration.CurrentValue.Enabled,
            Types = context.RestrictedContentTypes.Select(type => type.Name).Order().ToArray(),
            Items = rows.Select(item => new
            {
                item.Id, item.EntityType, item.EntityId, item.MinimumAge,
                DisplayName = string.IsNullOrWhiteSpace(labels.Label(item.EntityId.ToString()))
                    ? item.EntityId.ToString()
                    : labels.Label(item.EntityId.ToString())
            })
        });
    }

    [IgnoreETag]
    public static async Task<IResult> Delete(Guid id, HttpContext httpContext, AbstractCoreContext context)
    {
        var changed = await context.MarkSoftDeletedAsync(context.ContentRestrictions.OfKey(id), httpContext.RequestAborted);
        await context.SaveChangesAsync(httpContext.RequestAborted);
        return changed > 0 ? Results.NoContent() : Results.NotFound();
    }

    [IgnoreETag]
    public static async Task<IResult> Restore(Guid id, HttpContext httpContext, AbstractCoreContext context)
    {
        ContentRestriction? restriction;
        using (context.SoftDelete.IncludeDeleted())
        {
            restriction = await context.ContentRestrictions.OfKey(id)
                .OrderByDescending(item => EF.Property<long>(item, VersionedColumns.Version))
                .FirstOrDefaultAsync(httpContext.RequestAborted);
        }

        if (restriction is null)
        {
            return Results.NotFound();
        }

        var entityId = context.Entry(restriction)
            .Property<Guid>(ContentRestrictionConfiguration.EntityIdProperty).CurrentValue;
        if (await context.ContentRestrictions.AnyAsync(item =>
                item.EntityType == restriction.EntityType
                && EF.Property<Guid>(item, ContentRestrictionConfiguration.EntityIdProperty) == entityId,
                httpContext.RequestAborted))
        {
            return Results.Conflict();
        }

        var changed = await context.MarkRestoredAsync(context.ContentRestrictions.OfKey(id), httpContext.RequestAborted);
        await context.SaveChangesAsync(httpContext.RequestAborted);
        return changed > 0 ? Results.NoContent() : Results.NotFound();
    }

    [IgnoreETag]
    public static async Task<IResult> HardDelete(Guid id, HttpContext httpContext, AbstractCoreContext context)
    {
        var changed = await context.MarkHardDeletedAsync(context.ContentRestrictions.OfKey(id), httpContext.RequestAborted);
        await context.SaveChangesAsync(httpContext.RequestAborted);
        return changed > 0 ? Results.NoContent() : Results.NotFound();
    }

    [IgnoreETag]
    public static async Task<IResult> Get(
        string entityType,
        Guid id,
        HttpContext httpContext,
        AbstractCoreContext context,
        IOptionsMonitor<ContentRestrictionsConfiguration> configuration,
        IAuthorizationService authorization,
        IEnumerable<IContentLocalePermission> permissions)
    {
        var error = await Check(entityType, id, httpContext, context, authorization, permissions);
        if (!error.IsNone())
        {
            return error.Match(() => throw new InvalidOperationException(), value => value);
        }

        var minimumAge = await context.ContentRestrictions.LatestOf(context.ContentRestrictions)
            .Where(item => item.EntityType == entityType
                           && EF.Property<Guid>(item, ContentRestrictionConfiguration.EntityIdProperty) == id)
            .Select(item => (int?)item.MinimumAge).SingleOrDefaultAsync(httpContext.RequestAborted);
        return Results.Json(new { MinimumAge = minimumAge ?? 0, Enabled = configuration.CurrentValue.Enabled });
    }

    [IgnoreETag]
    public static async Task<IResult> Save(
        ContentRestrictionSaveRequest request, HttpContext httpContext, AbstractCoreContext context,
        IAuthorizationService authorization, IEnumerable<IContentLocalePermission> permissions)
    {
        if (request.MinimumAge is < 0 or > ContentAgePolicy.MaximumAge)
        {
            return Results.BadRequest();
        }

        var error = await Check(request.EntityType, request.EntityId, httpContext, context, authorization, permissions);
        if (!error.IsNone())
        {
            return error.Match(() => throw new InvalidOperationException(), value => value);
        }

        return await ContentAgeOptionEndpoints.ExecuteMutation(context, httpContext.RequestAborted, async () =>
        {
            var previous = await context.ContentRestrictions
                .Where(item => item.EntityType == request.EntityType
                               && EF.Property<Guid>(item, ContentRestrictionConfiguration.EntityIdProperty) == request.EntityId)
                .OrderByDescending(item => EF.Property<long>(item, VersionedColumns.Version))
                .Select(item => new
                {
                    Key = EF.Property<Guid>(item, VersionedColumns.Key),
                    Version = EF.Property<long>(item, VersionedColumns.Version),
                    item.MinimumAge
                }).FirstOrDefaultAsync(httpContext.RequestAborted);
            if (request.MinimumAge > 0 && request.MinimumAge != previous?.MinimumAge
                && !await context.IsActiveContentAgeOption(request.MinimumAge, httpContext.RequestAborted))
            {
                return Results.BadRequest();
            }
            var key = previous?.Key ?? Guid.NewGuid();
            var version = (previous?.Version ?? 0) + 1;
            var restriction = new ContentRestriction(request.EntityType, request.MinimumAge);
            context.ContentRestrictions.Add(restriction);
            context.Entry(restriction).StampVersionedKey(key, version);
            context.Entry(restriction).Property<Guid>(ContentRestrictionConfiguration.EntityIdProperty).CurrentValue =
                request.EntityId;
            await context.SaveChangesAsync(httpContext.RequestAborted);
            return Results.NoContent();
        });
    }

    private static async Task<Option<IResult>> Check(
        string entityType, Guid id, HttpContext httpContext, AbstractCoreContext context,
        IAuthorizationService authorization, IEnumerable<IContentLocalePermission> permissions)
    {
        if (id == Guid.Empty || !context.RestrictedContentTypes.Any(type => type.Name == entityType))
        {
            return Some<IResult>(Results.BadRequest());
        }

        if (!await authorization.HoldsGrantAsync(httpContext.User, "ContentRestriction.Write"))
        {
            return Some<IResult>(Results.StatusCode(StatusCodes.Status403Forbidden));
        }

        return await ContentLocaleEndpoints.Check(entityType, id, httpContext, context, authorization, permissions);
    }
}
