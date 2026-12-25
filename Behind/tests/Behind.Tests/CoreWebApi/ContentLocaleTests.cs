using System.Security.Claims;
using System.Text.Json;
using Behind.Common.Database;
using Behind.Common.Database.Raw;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Infrastructure.Localization;
using Behind.Core.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.Commands;
using Behind.Core.WebApi;
using Behind.Core.WebApi.Endpoints;
using Behind.Core.WebApi.Layouts;
using Behind.Core.WebApi.Middleware;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Routing.Patterns;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;

namespace Behind.Tests.CoreWebApi;

public sealed class ContentLocaleTests : IDisposable
{
    private readonly TestDbContextFactory factory = new();
    private static readonly ServiceProvider Services = new ServiceCollection().BuildServiceProvider();
    private static DefaultHttpContext EndpointContext() => new() { RequestServices = Services };
    private static LocaleCatalog Locales() =>
        new(new ManifestEmbeddedFileProvider(typeof(CoreModule).Assembly, "Frontend"));
    private static IAuthorizationService Authorization(bool allowed = false)
    {
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(allowed ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        return authorization;
    }

    public void Dispose() => factory.Dispose();

    private async Task<(Guid Neutral, Guid Hungarian, Guid English, Guid Child, Guid File)> Seed()
    {
        await using var context = factory.CreateContext();
        var neutral = Add("Neutral");
        var hungarian = Add("Hungarian");
        var english = Add("English");
        var child = new SiteSection(SiteSectionTheme.Normal, "Section", "Localized body", "", SiteSectionImagePosition.Left);
        context.SiteSections.Add(child);
        var childId = Guid.NewGuid();
        context.Entry(child).StampVersionedKey(childId, 1);
        context.Entry(child).Property<Guid>(SiteSectionConfiguration.SiteIdProperty).CurrentValue = hungarian;
        var file = new VfsFile(VfsTypes.Sites, "image.png", "image/png", 1);
        context.AddVfsFile(file, Some(hungarian));
        var fileId = Guid.NewGuid();
        context.Entry(file).StampVersionedKey(fileId, 1);
        await context.StageContentLocale(nameof(Site), hungarian, "hu-HU".ToOption());
        await context.StageContentLocale(nameof(Site), english, "en-US".ToOption());
        await context.SaveChangesAsync();
        return (neutral, hungarian, english, childId, fileId);

        Guid Add(string title)
        {
            var site = new Site(title, title.ToLowerInvariant(), "", DateTimeOffset.UtcNow);
            context.Sites.Add(site);
            var id = Guid.NewGuid();
            context.Entry(site).Property<Guid>(SiteConfiguration.SiteIdProperty).CurrentValue = id;
            context.Entry(site).Property<long>(SiteConfiguration.VersionProperty).CurrentValue = 1;
            return id;
        }
    }

    private static async Task Invoke(
        AbstractCoreContext context, HttpContext http, bool authorized = false, ILayoutService? layouts = null)
    {
        var middleware = new ContentLocaleMiddleware(_ => Task.CompletedTask);
        await middleware.InvokeAsync(http, context, Locales(), Authorization(authorized), layouts);
    }

    [Theory]
    [InlineData("?contentLocale=en-US", "hu-HU")]
    [InlineData("?contentLocale=hu-HU&contentLocale=hu-HU", "hu-HU")]
    public async Task ConflictingOrRepeatedLocaleInputsAreRejected(string query, string header)
    {
        await using var context = factory.CreateContext();
        var http = new DefaultHttpContext();
        http.Request.QueryString = new QueryString(query);
        http.Request.Headers[ContentLocaleMiddleware.Header] = header;

        await Invoke(context, http);

        Assert.Equal(StatusCodes.Status400BadRequest, http.Response.StatusCode);
    }

    [Fact]
    public async Task MultipleHeaderLocalesAreRejected()
    {
        await using var context = factory.CreateContext();
        var http = new DefaultHttpContext();
        http.Request.Headers[ContentLocaleMiddleware.Header] = new[] { "hu-HU", "en-US" };

        await Invoke(context, http);

        Assert.Equal(StatusCodes.Status400BadRequest, http.Response.StatusCode);
    }

    [Theory]
    [InlineData(null, null, true, null)]
    [InlineData("HU-hu", null, true, "hu-HU")]
    [InlineData(null, "?contentLocale=en-US", true, "en-US")]
    [InlineData("hu-HU", "?contentLocale=hu-HU", true, "hu-HU")]
    [InlineData("hu-HU", "?contentLocale=HU-hu", false, null)]
    [InlineData("hu-HU,en-US", null, false, null)]
    [InlineData("", null, false, null)]
    [InlineData(null, "?contentLocale=", false, null)]
    [InlineData("xx-XX", null, false, null)]
    [InlineData(null, "?contentLocale=not%20a%20locale", false, null)]
    [InlineData(null, "?contentLocale=en-US&contentLocale=en-US", false, null)]
    public void LocaleSelectionHandlesMissingMatchingAndConflictingInputs(
        string? header, string? query, bool valid, string? expected)
    {
        var http = new DefaultHttpContext();
        if (header is not null)
        {
            http.Request.Headers[ContentLocaleMiddleware.Header] = header;
        }
        if (query is not null)
        {
            http.Request.QueryString = new QueryString(query);
        }
        LocaleInfo[] available = [new("hu-HU", "Hungarian"), new("en-US", "English")];

        Assert.Equal((valid, expected), ContentLocaleMiddleware.SelectLocale(http, available));
    }

    [Fact]
    public void LocaleSelectionRejectsRepeatedIdenticalHeaders()
    {
        var http = new DefaultHttpContext();
        http.Request.Headers[ContentLocaleMiddleware.Header] = new[] { "hu-HU", "hu-HU" };

        Assert.Equal((false, (string?)null),
            ContentLocaleMiddleware.SelectLocale(http, [new("hu-HU", "Hungarian")]));
    }

    [Fact]
    public async Task InvalidMultipleHeadersShortCircuitWithoutCallingNext()
    {
        await using var context = factory.CreateContext();
        var http = new DefaultHttpContext();
        http.Request.Headers[ContentLocaleMiddleware.Header] = new[] { "hu-HU", "en-US" };
        var called = false;
        var middleware = new ContentLocaleMiddleware(_ =>
        {
            called = true;
            return Task.CompletedTask;
        });

        await middleware.InvokeAsync(http, context, Locales(), Authorization());

        Assert.Equal(StatusCodes.Status400BadRequest, http.Response.StatusCode);
        Assert.False(called);
    }

    [Theory]
    [InlineData(null, null, 0)]
    [InlineData("hu-HU", "Hungarian", 1)]
    [InlineData("HU-hu", "Hungarian", 1)]
    [InlineData("en-US", "English", 0)]
    public async Task PublicListsIncludeUnlocalizedContentAndKeepOwnedContentLocaleScoped(
        string? locale, string? localizedTitle, int owned)
    {
        await Seed();
        await using var context = factory.CreateContext();
        var http = new DefaultHttpContext();
        if (locale is not null)
        {
            http.Request.Headers[ContentLocaleMiddleware.Header] = locale;
        }
        http.Request.Headers["X-Content-All-Locales"] = "true";
        await Invoke(context, http, true);
        var visibleTitles = await context.Sites.Select(site => site.Title).ToArrayAsync();
        Assert.Contains("Neutral", visibleTitles);
        Assert.Equal(locale is null ? 1 : 2, visibleTitles.Length);
        if (localizedTitle is not null)
        {
            Assert.Contains(localizedTitle, visibleTitles);
        }
        Assert.Equal(owned, await context.SiteSections.CountAsync());
        Assert.Equal(owned, await context.VfsFiles.CountAsync());
        Assert.False(context.IncludeAllContentLocales);
        Assert.Equal("private, no-store", http.Response.Headers.CacheControl);
        Assert.Contains(ContentLocaleMiddleware.Header, http.Response.Headers.Vary.ToString());
    }

    [Fact]
    public async Task DirectLocaleQueriesIncludeUnassignedContentAsSharedContent()
    {
        await Seed();
        await using var context = factory.CreateContext();
        var localized = await context.InContentLocale(context.Sites, nameof(Site), "hu-HU".ToOption())
            .Select(site => site.Title).ToArrayAsync();
        var unlocalized = await context.InContentLocale(context.Sites, nameof(Site), ((string?)null).ToOption())
            .Select(site => site.Title).ToArrayAsync();

        Assert.Contains("Neutral", localized);
        Assert.Contains("Hungarian", localized);
        Assert.DoesNotContain("English", localized);
        Assert.Equal(["Neutral"], unlocalized);
    }

    [Fact]
    public async Task FindContentLocaleReturnsMissingAndCurrentAssignmentsWithoutAddingARevision()
    {
        var ids = await Seed();
        await using var context = factory.CreateContext();

        Assert.Equal(Some("hu-HU"), await context.FindContentLocale(nameof(Site), ids.Hungarian));
        Assert.Equal(None, await context.FindContentLocale(nameof(Site), ids.Neutral));
        Assert.Equal(None, await context.FindContentLocale(nameof(Site), Guid.NewGuid()));

        var assignmentCount = await context.ContentLocales.CountAsync();
        await context.StageContentLocale(nameof(Site), ids.Hungarian, "hu-HU".ToOption());
        await context.SaveChangesAsync();

        Assert.Equal(assignmentCount, await context.ContentLocales.CountAsync());
    }

    [Fact]
    public async Task FindContentLocaleUsesLatestRevisionAndNeutralAssignmentIsIdempotent()
    {
        var ids = await Seed();
        await using var context = factory.CreateContext();
        await context.StageContentLocale(nameof(Site), ids.Hungarian, "en-US".ToOption());
        await context.SaveChangesAsync();
        Assert.Equal(Some("en-US"), await context.FindContentLocale(nameof(Site), ids.Hungarian));

        await context.StageContentLocale(nameof(Site), ids.Hungarian, ((string?)null).ToOption());
        await context.SaveChangesAsync();
        Assert.Equal(None, await context.FindContentLocale(nameof(Site), ids.Hungarian));
        var count = await context.ContentLocales.CountAsync();

        await context.StageContentLocale(nameof(Site), ids.Hungarian, ((string?)null).ToOption());
        await context.SaveChangesAsync();

        Assert.Equal(count, await context.ContentLocales.CountAsync());
    }

    [Fact]
    public async Task ContentLocaleExtensionsExposeLocalizedTypesAndCheckItemsAndSlugConflicts()
    {
        var ids = await Seed();
        await using var context = factory.CreateContext();

        Assert.Contains(typeof(Site), context.LocalizedContentTypes);
        Assert.Contains(typeof(SiteSection), context.LocalizedContentTypes);
        Assert.Equal(SiteConfiguration.SiteIdProperty, context.ContentKeyProperty(typeof(Site)));
        Assert.True(await context.ContentItemExists(typeof(Site), ids.Hungarian));
        Assert.True(await context.ContentItemExists(typeof(SiteSection), ids.Child));
        Assert.False(await context.ContentItemExists(typeof(Site), Guid.NewGuid()));
        Assert.False(await context.HasContentLocaleSlugConflict(
            typeof(SiteSection), ids.Child, "hu-HU".ToOption()));

        var duplicate = new Site("Duplicate", "hungarian", "", DateTimeOffset.UtcNow);
        context.Sites.Add(duplicate);
        var duplicateId = Guid.NewGuid();
        context.Entry(duplicate).Property<Guid>(SiteConfiguration.SiteIdProperty).CurrentValue = duplicateId;
        context.Entry(duplicate).Property<long>(SiteConfiguration.VersionProperty).CurrentValue = 1;
        await context.SaveChangesAsync();

        Assert.True(await context.HasContentLocaleSlugConflict(
            typeof(Site), duplicateId, "hu-HU".ToOption()));
    }

    [Fact]
    public async Task ExplicitlyLocalizedChildStillRequiresVisibleParent()
    {
        var ids = await Seed();
        await using var context = factory.CreateContext();
        await context.StageContentLocale(nameof(SiteSection), ids.Child, "en-US".ToOption());
        await context.SaveChangesAsync();
        var http = new DefaultHttpContext();
        http.Request.Headers[ContentLocaleMiddleware.Header] = "en-US";
        await Invoke(context, http);
        Assert.Empty(await context.SiteSections.ToListAsync());
    }

    [Fact]
    public async Task EqualIdsOfDifferentEntityTypesNeverOverwriteEachOthersLocale()
    {
        var ids = await Seed();
        await using var context = factory.CreateContext();
        var carousel = new Carousel(5);
        context.Carousels.Add(carousel);
        context.Entry(carousel).StampVersionedKey(ids.Hungarian, 1);
        await context.StageContentLocale(nameof(Carousel), ids.Hungarian, "en-US".ToOption());
        await context.SaveChangesAsync();
        var http = new DefaultHttpContext();
        http.Request.Headers[ContentLocaleMiddleware.Header] = "hu-HU";
        await Invoke(context, http);
        Assert.Contains(await context.Sites.Select(site => site.Title).ToArrayAsync(), title => title == "Hungarian");
        Assert.Empty(await context.Carousels.ToListAsync());
    }

    [Fact]
    public async Task ClearingChildLocaleRestoresInheritance()
    {
        var ids = await Seed();
        await using var context = factory.CreateContext();
        await context.StageContentLocale(nameof(SiteSection), ids.Child, "en-US".ToOption());
        await context.SaveChangesAsync();
        await context.StageContentLocale(nameof(SiteSection), ids.Child, ((string?)null).ToOption());
        await context.SaveChangesAsync();
        var http = new DefaultHttpContext();
        http.Request.Headers[ContentLocaleMiddleware.Header] = "hu-HU";
        await Invoke(context, http);
        Assert.Single(await context.SiteSections.ToListAsync());
    }

    [Theory]
    [InlineData("/sites", "Site.Read", true, true)]
    [InlineData("/sites", "Site.Read", false, false)]
    [InlineData("/news/{id:guid}", "News.Write", true, false)]
    [InlineData("/news/manage", "News.Read", true, true)]
    public async Task OnlyActualAuthorizedManagementEndpointsCanSeeEveryLocale(
        string route, string policy, bool authorized, bool all)
    {
        await Seed();
        await using var context = factory.CreateContext();
        var http = new DefaultHttpContext();
        http.Request.Method = "GET";
        http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "editor")], "test"));
        http.SetEndpoint(new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse(route), 0,
            new EndpointMetadataCollection(new AuthorizeAttribute(policy)), "test"));
        await Invoke(context, http, authorized);
        Assert.Equal(all, context.IncludeAllContentLocales);
        Assert.Equal(all ? 3 : 1, await context.Sites.CountAsync());
    }

    [Theory]
    [InlineData("/content-restrictions/{entityType}/{id:guid}")]
    [InlineData("/content-restrictions")]
    public async Task RestrictionAssignmentEndpointsResolveEntityPermissionsAcrossLocales(string route)
    {
        await Seed();
        await using var context = factory.CreateContext();
        var http = new DefaultHttpContext();
        http.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "editor")], "test"));
        http.SetEndpoint(new RouteEndpoint(_ => Task.CompletedTask, RoutePatternFactory.Parse(route), 0,
            new EndpointMetadataCollection(new AuthorizeAttribute()), "test"));
        await Invoke(context, http);
        Assert.True(context.IncludeAllContentLocales);
        Assert.Equal(3, await context.Sites.CountAsync());
    }

    [Theory]
    [InlineData("")]
    [InlineData("xx-XX")]
    [InlineData("*")]
    public async Task InvalidLocaleCannotFallBackToNeutral(string locale)
    {
        await using var context = factory.CreateContext();
        var http = new DefaultHttpContext();
        http.Request.Headers[ContentLocaleMiddleware.Header] = locale;
        await Invoke(context, http);
        Assert.Equal(400, http.Response.StatusCode);
    }

    [Fact]
    public async Task AssignmentRequiresExistingEntityEditPolicyAndVersionsAreAppendOnly()
    {
        var ids = await Seed();
        await using var context = factory.CreateContext();
        var http = EndpointContext();
        var request = new ContentLocaleSaveRequest(nameof(Site), ids.Neutral, "hu-HU");
        var forbidden = await ContentLocaleEndpoints.Save(request, http, context, Locales(), Authorization(), []);
        Assert.Equal(403, Assert.IsAssignableFrom<IStatusCodeHttpResult>(forbidden).StatusCode);
        Assert.IsType<NoContent>(await ContentLocaleEndpoints.Save(request, http, context, Locales(), Authorization(true), []));
        Assert.IsType<NoContent>(await ContentLocaleEndpoints.Save(request with { Locale = null },
            http, context, Locales(), Authorization(true), []));
        Assert.Equal(2, await context.ContentLocales.CountAsync(item =>
            EF.Property<Guid>(item, ContentLocaleConfiguration.EntityIdProperty) == ids.Neutral));
        Assert.Equal(None, await context.FindContentLocale(nameof(Site), ids.Neutral));
    }

    [Fact]
    public async Task AssignmentReadIncludesEffectiveInheritedLocaleForEditorPreviews()
    {
        var ids = await Seed();
        await using var context = factory.CreateContext();
        var result = await ContentLocaleEndpoints.Get(nameof(SiteSection), ids.Child,
            EndpointContext(), context, Authorization(true), []);
        var value = Assert.IsAssignableFrom<IValueHttpResult>(result).Value;
        var json = JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(JsonValueKind.Null, json.GetProperty("locale").ValueKind);
        Assert.Equal("hu-HU", json.GetProperty("effectiveLocale").GetString());
    }

    [Fact]
    public async Task AssignmentReadDistinguishesMissingNeutralAndExplicitLocale()
    {
        var ids = await Seed();
        await using var context = factory.CreateContext();
        var missing = await ContentLocaleEndpoints.Get(nameof(Site), Guid.NewGuid(),
            EndpointContext(), context, Authorization(true), []);
        Assert.Equal(404, Assert.IsAssignableFrom<IStatusCodeHttpResult>(missing).StatusCode);

        foreach (var (id, expected) in new[] { (ids.Neutral, (string?)null), (ids.Hungarian, "hu-HU") })
        {
            var result = await ContentLocaleEndpoints.Get(nameof(Site), id,
                EndpointContext(), context, Authorization(true), []);
            var json = JsonSerializer.SerializeToElement(Assert.IsAssignableFrom<IValueHttpResult>(result).Value,
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            Assert.Equal(expected, json.GetProperty("locale").GetString());
            Assert.Equal(expected, json.GetProperty("effectiveLocale").GetString());
        }
    }

    [Fact]
    public async Task BatchedAssignmentReadsAuthorizeEachEntityAndReturnInheritedScopes()
    {
        var ids = await Seed();
        await using var context = factory.CreateContext();
        var request = new ContentLocaleQueryRequest(
            [new(nameof(Site), ids.Hungarian), new(nameof(SiteSection), ids.Child), new(nameof(Site), Guid.NewGuid())]);
        var result = await ContentLocaleEndpoints.Query(request, EndpointContext(), context, Authorization(true), []);
        var value = Assert.IsAssignableFrom<IValueHttpResult>(result).Value;
        var json = JsonSerializer.SerializeToElement(value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var items = json.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal("hu-HU", items[0].GetProperty("locale").GetString());
        Assert.Equal(JsonValueKind.Null, items[1].GetProperty("locale").ValueKind);
        Assert.Equal("hu-HU", items[1].GetProperty("effectiveLocale").GetString());
        Assert.Equal(404, items[2].GetProperty("status").GetInt32());
        var denied = await ContentLocaleEndpoints.Query(request, EndpointContext(), context, Authorization(), []);
        var forbidden = JsonSerializer.SerializeToElement(Assert.IsAssignableFrom<IValueHttpResult>(denied).Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)).GetProperty("items").EnumerateArray();
        Assert.All(forbidden, item =>
        {
            Assert.Equal(403, item.GetProperty("status").GetInt32());
            Assert.Equal(JsonValueKind.Null, item.GetProperty("effectiveLocale").ValueKind);
        });
    }

    [Fact]
    public async Task BatchedAssignmentReadsRejectInvalidOrDuplicateItems()
    {
        var id = Guid.NewGuid();
        ContentLocaleQueryItem valid = new(nameof(Site), id);
        IReadOnlyList<ContentLocaleQueryItem>[] invalid =
        [
            null!,
            [],
            Enumerable.Range(0, 101).Select(_ => new ContentLocaleQueryItem(nameof(Site), Guid.NewGuid())).ToArray(),
            [null!],
            [new(" ", id)],
            [new(new string('x', 201), id)],
            [valid, valid]
        ];

        foreach (var items in invalid)
        {
            var result = await ContentLocaleEndpoints.Query(
                new ContentLocaleQueryRequest(items), EndpointContext(), null!, Authorization(true), []);
            Assert.IsType<BadRequest>(result);
        }
    }

    [Fact]
    public async Task SameAliasInDifferentLocalesIsSavedAtomicallyAndSameLocaleConflicts()
    {
        await using var context = factory.CreateContext();
        var commands = new RouteAliasCommands(context);
        context.ContentLocaleSpecified = true;
        context.SelectedContentLocale = "hu-HU".ToOption();
        var hungarian = Assert.IsType<RouteAliasSaveResult.Saved>(
            await commands.Create(new("shared", "#/news")));
        context.SelectedContentLocale = "en-US".ToOption();
        var english = Assert.IsType<RouteAliasSaveResult.Saved>(
            await commands.Create(new("shared", "#/articles")));
        Assert.IsType<RouteAliasSaveResult.AliasTaken>(await commands.Create(new("shared", "#/galleries")));
        Assert.Equal(Some("hu-HU"), await context.FindContentLocale(nameof(RouteAlias), hungarian.Id.Key));
        Assert.Equal(Some("en-US"), await context.FindContentLocale(nameof(RouteAlias), english.Id.Key));
    }

    [Fact]
    public async Task SameSiteSlugPerLocaleAndStableChildAssignmentsSurviveVersioning()
    {
        await using var context = factory.CreateContext();
        await using var versions = factory.CreateVersioningContext();
        var commands = new SiteCommands(context, versions, TimeProvider.System,
            Substitute.For<IVfsCommands>(), Substitute.For<ICarouselCommands>());
        context.ContentLocaleSpecified = true;
        context.SelectedContentLocale = "hu-HU".ToOption();
        var draft = new ISiteCommands.SiteSectionDraft(SiteSectionTheme.Normal, "Child", "Body", None, "",
            SiteSectionImagePosition.Left);
        var first = Assert.IsType<SiteSaveResult.Saved>(await commands.Create(
            "Hungarian", "shared", "", false, false, Some<IReadOnlyList<ISiteCommands.SiteSectionDraft>>([draft])));
        var section = await context.SiteSections.SingleAsync();
        var child = context.Entry(section).Property<Guid>(VersionedColumns.Key).CurrentValue;
        await context.StageContentLocale(nameof(SiteSection), child, "hu-HU".ToOption());
        await context.SaveChangesAsync();
        Assert.IsType<SiteSaveResult.Saved>(await commands.SaveVersion(first.Id.Key, "Updated", "shared", "", false,
            false, Some<IReadOnlyList<ISiteCommands.SiteSectionDraft>>([draft with { Id = Some(child) }])));
        Assert.Equal(2, await context.SiteSections.CountAsync(item => EF.Property<Guid>(item, VersionedColumns.Key) == child));
        Assert.Equal(Some("hu-HU"), await context.FindContentLocale(nameof(SiteSection), child));
        context.SelectedContentLocale = "en-US".ToOption();
        Assert.IsType<SiteSaveResult.Saved>(await commands.Create("English", "shared", "", false));
        Assert.IsType<SiteSaveResult.SlugTaken>(await commands.Create("Conflict", "shared", "", false));
        Assert.IsType<SiteSaveResult.UnknownImage>(await commands.Create("Foreign child", "foreign", "", false,
            false, Some<IReadOnlyList<ISiteCommands.SiteSectionDraft>>([draft with { Id = Some(child) }])));
    }

    [Fact]
    public async Task RootDownloadFolderSlugIsUniqueOnlyWithinItsLocale()
    {
        await using var context = factory.CreateContext();
        var commands = new DownloadFolderCommands(context, Substitute.For<IVfsCommands>());
        context.ContentLocaleSpecified = true;
        context.SelectedContentLocale = "hu-HU".ToOption();
        Assert.IsType<DownloadFolderSaveResult.Saved>(await commands.Create(None, new("shared", "Hungarian")));
        context.SelectedContentLocale = "en-US".ToOption();
        Assert.IsType<DownloadFolderSaveResult.Saved>(await commands.Create(None, new("shared", "English")));
        Assert.IsType<DownloadFolderSaveResult.SlugTaken>(await commands.Create(None, new("shared", "Duplicate")));
    }

    [Fact]
    public async Task MetadataSoftDeleteRestoreAndNewVersionPreserveHistory()
    {
        await using (var seed = factory.CreateContext())
        {
            await seed.EnsureBuiltInUsersAsync();
        }
        await using var context = factory.CreateAuditedContext(Behind.Core.Database.Auditing.AuditActor.Autonomous);
        var contentId = Guid.NewGuid();
        await context.StageContentLocale(nameof(Site), contentId, "hu-HU".ToOption());
        await context.SaveChangesAsync();
        var key = await context.ContentLocales.Select(item => EF.Property<Guid>(item, VersionedColumns.Key)).SingleAsync();
        await context.MarkSoftDeletedAsync(context.ContentLocales.OfKey(key));
        await context.SaveChangesAsync();
        Assert.Empty(await context.ContentLocales.ToListAsync());
        await context.StageContentLocale(nameof(Site), contentId, "hu-HU".ToOption());
        await context.SaveChangesAsync();
        Assert.Equal(Some("hu-HU"), await context.FindContentLocale(nameof(Site), contentId));
        using var scope = context.SoftDelete.IncludeDeleted();
        Assert.Equal(2, await context.ContentLocales.CountAsync());
        await context.MarkRestoredAsync(context.ContentLocales.OfKey(key));
        await context.SaveChangesAsync();
        Assert.Equal(2, await context.ContentLocales.CountAsync());
    }

    [Theory]
    [InlineData("hu-HU")]
    [InlineData("en-US")]
    [InlineData(null)]
    public async Task StagingAfterDeletedAssignmentCreatesNewRevision(string? locale)
    {
        await using (var seed = factory.CreateContext())
        {
            await seed.EnsureBuiltInUsersAsync();
        }

        var contentId = Guid.NewGuid();
        await using var context = factory.CreateAuditedContext(Behind.Core.Database.Auditing.AuditActor.Autonomous);
        await context.StageContentLocale(nameof(Site), contentId, "hu-HU".ToOption());
        await context.SaveChangesAsync();
        var key = await context.ContentLocales.Select(item => EF.Property<Guid>(item, VersionedColumns.Key)).SingleAsync();
        await context.MarkSoftDeletedAsync(context.ContentLocales.OfKey(key));
        await context.SaveChangesAsync();

        await context.StageContentLocale(nameof(Site), contentId, locale.ToOption());
        await context.SaveChangesAsync();

        Assert.Equal(locale.ToOption(), await context.FindContentLocale(nameof(Site), contentId));
        using (context.SoftDelete.IncludeDeleted())
        {
            var revisions = await context.ContentLocales.OfKey(key)
                .OrderBy(item => EF.Property<long>(item, VersionedColumns.Version))
                .Select(item => new { Version = EF.Property<long>(item, VersionedColumns.Version), item.Locale })
                .ToArrayAsync();
            Assert.Equal(2, revisions.Length);
            Assert.Equal((1L, "hu-HU"), (revisions[0].Version, revisions[0].Locale));
            Assert.Equal((2L, locale), (revisions[1].Version, revisions[1].Locale));
        }
    }

    [Fact]
    public async Task MetadataHasRawEditorAndHumanReadableAuditLabels()
    {
        await using var context = factory.CreateContext();
        var id = Guid.NewGuid();
        var assignment = new ContentLocale(nameof(Site), "hu-HU");
        context.ContentLocales.Add(assignment);
        context.Entry(assignment).StampVersionedKey(id, 1);
        context.Entry(assignment).Property<Guid>(ContentLocaleConfiguration.EntityIdProperty).CurrentValue = Guid.NewGuid();
        await context.SaveChangesAsync();
        Assert.Contains(context.RawTables, table => table.Name == "ContentLocales");
        var labels = await context.ResolveAuditLabelsAsync([id], []);
        Assert.Equal("Site locale hu-HU", labels.Label(id.ToString()));
    }

    [Fact]
    public void SiteAndAliasDraftsDistinguishOmittedLocaleFromExplicitNeutral()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var omitted = JsonSerializer.Deserialize<RouteAliasEndpoints.SaveRouteAliasRequest>(
            """{"alias":"hello","target":"#/news"}""", options)!;
        var neutral = JsonSerializer.Deserialize<RouteAliasEndpoints.SaveRouteAliasRequest>(
            """{"alias":"hello","target":"#/news","contentLocale":null}""", options)!;
        Assert.False(omitted.ContentLocaleSpecified);
        Assert.True(neutral.ContentLocaleSpecified);
        Assert.Null(neutral.ContentLocale);
    }

    [Fact]
    public async Task LayoutsIncludeSharedAndSelectedLocaleDefaultsAssignmentsAndContent()
    {
        var layouts = Substitute.For<ILayoutService>();
        layouts.Read(Arg.Any<CancellationToken>()).Returns(new LayoutConfiguration
        {
            Layouts =
            [
                new(),
                new() { Id = "hungarian", Locale = "hu-HU" },
                new() { Id = "english", Locale = "en-US" }
            ],
            Assignments = [new("#/news", "default"), new("#/news", "hungarian"), new("#/articles", "english")]
        });
        var http = new DefaultHttpContext();
        http.Items[ContentLocaleMiddleware.Header] = "hu-HU";
        var availability = new ModuleAvailability(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?>()).Build());
        var result = await LayoutEndpoints.Get(layouts, CancellationToken.None, NotesModule.Catalog, availability, http);
        var value = Assert.IsType<LayoutConfiguration>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
        Assert.Equal("default", value.DefaultLayout);
        Assert.Equal(["default", "hungarian"], value.Layouts.Select(layout => layout.Id));
        Assert.Equal(["#/news", "#/news"], value.Assignments.Select(assignment => assignment.Route));
        Assert.Contains(CoreModule.Descriptor.Widgets, widget => widget.Key == "core.locale-switch");
        Assert.True(ModuleCatalog.Create([CoreModule.Descriptor]).Match(_ => false, _ => true));
    }
}
