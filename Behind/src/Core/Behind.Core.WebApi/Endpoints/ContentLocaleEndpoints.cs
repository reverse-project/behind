using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Filters;
using Behind.Common.WebApi.Infrastructure.Localization;
using Behind.Common.WebApi.Middleware;
using Behind.Core.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Domain;
using Behind.Core.WebApi.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Endpoints;

public sealed record ContentLocaleSaveRequest(
    [property: Required, MaxLength(200)] string EntityType,
    Guid EntityId,
    [property: MaxLength(100)] string? Locale);

public sealed record ContentLocaleQueryItem(string EntityType, Guid EntityId);

public sealed record ContentLocaleQueryRequest(IReadOnlyList<ContentLocaleQueryItem> Items);

public sealed record ContentLocaleQueryResult(
    string EntityType, Guid EntityId, int Status, string? Locale, string? EffectiveLocale);

public static partial class ContentLocaleEndpoints
{
    private static readonly IReadOnlyDictionary<string, string> CorePolicies = new Dictionary<string, string>
    {
        [nameof(Site)] = "Site.Write",
        [nameof(SiteSection)] = "Site.Write",
        [nameof(News)] = "News.Write",
        [nameof(NewsCategory)] = "News.Write",
        [nameof(Article)] = "Article.Write",
        [nameof(ArticleCategory)] = "Article.Write",
        [nameof(Gallery)] = "Gallery.Write",
        [nameof(GalleryItem)] = "Gallery.Write",
        [nameof(Carousel)] = "Site.Write",
        [nameof(CarouselSlide)] = "Site.Write",
        [nameof(Download)] = "Download.Write",
        [nameof(DownloadFolder)] = "Download.Write",
        [nameof(Menu)] = "Menu.Write",
        [nameof(MenuItem)] = "Menu.Write",
        [nameof(RouteAlias)] = "RouteAlias.Write",
        [nameof(Message)] = "Message.Write"
    };

    [IgnoreETag]
    public static async Task<IResult> List(LocaleCatalog locales, CancellationToken cancellationToken) =>
        Results.Json(new { Locales = (await locales.ListAsync(cancellationToken)).Select(item => item.Code).ToArray() });

    [IgnoreETag]
    public static async Task<IResult> Get(
        string entityType, Guid id, HttpContext http, AbstractCoreContext context,
        IAuthorizationService authorization, IEnumerable<IContentLocalePermission> permissions)
    {
        var error = await Check(entityType, id, http, context, authorization, permissions);
        if (!error.IsNone())
        {
            return error.Match(() => throw new InvalidOperationException(), value => value);
        }

        var assignments = await context.ContentLocales.LatestOf(context.ContentLocales)
            .Select(item => new ContentLocaleItem(
                item.EntityType, EF.Property<Guid>(item, ContentLocaleConfiguration.EntityIdProperty), item.Locale))
            .ToListAsync(http.RequestAborted);
        var scope = await context.ResolveContentLocales(assignments, null, http.RequestAborted);
        return Results.Json(new
        {
            Locale = (await context.FindContentLocale(entityType, id, http.RequestAborted))
                .Match<string?>(() => null, value => value),
            EffectiveLocale = scope.EffectiveLocales.GetValueOrDefault(entityType + ":" + id)
        });
    }

    [IgnoreETag]
    public static async Task<IResult> Query(
        ContentLocaleQueryRequest request, HttpContext http, AbstractCoreContext context,
        IAuthorizationService authorization, IEnumerable<IContentLocalePermission> permissions)
    {
        if (request.Items is null || request.Items.Count is < 1 or > 100
            || request.Items.Any(item => item is null || string.IsNullOrWhiteSpace(item.EntityType) || item.EntityType.Length > 200)
            || request.Items.Distinct().Count() != request.Items.Count)
        {
            return Results.BadRequest();
        }
        var statuses = new List<(ContentLocaleQueryItem Item, int Status)>();
        foreach (var item in request.Items)
        {
            var error = await Check(item.EntityType, item.EntityId, http, context, authorization, permissions);
            statuses.Add((item, error.Match(
                () => StatusCodes.Status200OK,
                result => (result as IStatusCodeHttpResult)?.StatusCode ?? StatusCodes.Status200OK)));
        }
        var assignments = statuses.Any(item => item.Status == StatusCodes.Status200OK)
            ? await context.ContentLocales.LatestOf(context.ContentLocales)
                .Select(item => new ContentLocaleItem(
                    item.EntityType, EF.Property<Guid>(item, ContentLocaleConfiguration.EntityIdProperty), item.Locale))
                .ToListAsync(http.RequestAborted)
            : [];
        var scope = assignments.Count > 0
            ? await context.ResolveContentLocales(assignments, null, http.RequestAborted)
            : new ContentLocaleScope([], new Dictionary<string, string?>());
        var explicitLocales = assignments.ToDictionary(item => item.EntityType + ":" + item.EntityId, item => item.Locale);
        return Results.Json(new
        {
            Items = statuses.Select(item => new ContentLocaleQueryResult(item.Item.EntityType, item.Item.EntityId, item.Status,
                item.Status == StatusCodes.Status200OK
                    ? explicitLocales.GetValueOrDefault(item.Item.EntityType + ":" + item.Item.EntityId) : null,
                item.Status == StatusCodes.Status200OK
                    ? scope.EffectiveLocales.GetValueOrDefault(item.Item.EntityType + ":" + item.Item.EntityId) : null)).ToArray()
        });
    }

    [IgnoreETag]
    public static async Task<IResult> Save(
        ContentLocaleSaveRequest request, HttpContext http, AbstractCoreContext context, LocaleCatalog locales,
        IAuthorizationService authorization, IEnumerable<IContentLocalePermission> permissions)
    {
        var error = await Check(request.EntityType, request.EntityId, http, context, authorization, permissions);
        if (!error.IsNone())
        {
            return error.Match(() => throw new InvalidOperationException(), value => value);
        }

        var locale = await Normalize(request.Locale.ToOption(), locales, http.RequestAborted);
        if (request.Locale is not null && locale.IsNone())
        {
            return Results.BadRequest();
        }
        var normalizedLocale = locale.Match<string?>(() => null, value => value);

        var conflicts = request.EntityType switch
        {
            nameof(Site) => context.InContentLocale(context.Sites, nameof(Site), normalizedLocale.ToOption())
                .AnyAsync(candidate => EF.Property<Guid>(candidate, "SiteId") != request.EntityId
                    && context.Sites.Where(current => Microsoft.EntityFrameworkCore.EF.Property<Guid>(current, "SiteId") == request.EntityId)
                        .Any(current => current.Slug == candidate.Slug), http.RequestAborted),
            nameof(RouteAlias) => context.InContentLocale(context.RouteAliases.LatestOf(context.RouteAliases), nameof(RouteAlias), normalizedLocale.ToOption())
                .AnyAsync(candidate => EF.Property<Guid>(candidate, VersionedColumns.Key) != request.EntityId
                    && context.RouteAliases.OfKey(request.EntityId).LatestOf(context.RouteAliases).Any(current => current.Alias == candidate.Alias), http.RequestAborted),
            _ => context.HasContentLocaleSlugConflict(
                context.LocalizedContentTypes.Single(type => type.Name == request.EntityType),
                request.EntityId, normalizedLocale.ToOption(), http.RequestAborted)
        };
        if (await conflicts)
        {
            return Results.Conflict();
        }

        await context.StageContentLocale(request.EntityType, request.EntityId, normalizedLocale.ToOption(), http.RequestAborted);
        try
        {
            await context.SaveChangesAsync(http.RequestAborted);
        }
        catch (Microsoft.EntityFrameworkCore.DbUpdateException)
        {
            context.ChangeTracker.Clear();
            return Results.Conflict();
        }

        return Results.NoContent();
    }

    public static Task<Option<string>> Normalize(Option<string> locale, LocaleCatalog locales, CancellationToken cancellationToken) =>
        locales.NormalizeContentLocale(locale, cancellationToken);

    internal static async Task<Option<IResult>> Check(
        string entityType, Guid id, HttpContext http, AbstractCoreContext context,
        IAuthorizationService authorization, IEnumerable<IContentLocalePermission> permissions)
    {
        if (http.RequestServices.GetService<ModuleAvailability>() is { } availability
            && !availability.IsEntityEnabled(context.Modules, entityType))
        {
            return Some<IResult>(Results.NotFound());
        }

        var type = context.LocalizedContentTypes.SingleOrDefault(type => type.Name == entityType);
        if (type is null || id == Guid.Empty)
        {
            return Some<IResult>(Results.BadRequest());
        }

        var policy = EditPolicy(context, entityType);
        var permission = permissions.FirstOrDefault(item => item.EntityType == entityType);
        var allowed = permission is not null
            ? await permission.CanEdit(http, id)
            : await policy.Match(
                () => Task.FromResult(false),
                policyName => authorization.HoldsGrantAsync(http.User, policyName));
        if (!allowed)
        {
            return Some<IResult>(Results.StatusCode(StatusCodes.Status403Forbidden));
        }

        return await context.ContentItemExists(type, id, http.RequestAborted)
            ? None
            : Some<IResult>(Results.NotFound());
    }

    public static Option<string> EditPolicy(AbstractCoreContext context, string entityType) =>
        CorePolicies.GetValueOrDefault(entityType).ToOption().OrElse(() =>
            context.Modules.Databases
                .Select(database => database.ContentLocaleEditPolicies.GetValueOrDefault(entityType))
                .FirstOrDefault(item => item is not null).ToOption());
}
