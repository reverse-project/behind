using System.Security.Claims;
using static Behind.Common.FunctionalExtensions;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Infrastructure.Localization;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Domain;
using Behind.Core.WebApi.Endpoints;
using Behind.Core.WebApi.Layouts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using NSubstitute;

namespace Behind.Tests.CoreWebApi.Endpoints;

public sealed class LayoutEndpointsTests
{
    private static ModuleCatalog Catalog => NotesModule.Catalog;
    private static ModuleAvailability EnabledAvailability => new(new ConfigurationBuilder().AddInMemoryCollection(
        new Dictionary<string, string?>()).Build());

    private static LayoutConfiguration Configuration() => new()
    {
        Layouts = [new SiteLayout(), new SiteLayout { Id = "deleted", Name = "Deleted", Deleted = true }]
    };

    [Theory]
    [InlineData("GET", null)]
    [InlineData("POST", "Configuration.Manage")]
    public async Task ImageRoutes_RequireConfigurationManagementOnlyForUploads(string method, string? policy)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddScoped(_ => Substitute.For<ILayoutService>());
        builder.Services.AddScoped(_ => Substitute.For<IVfsCommands>());
        builder.Services.AddScoped(_ => Substitute.For<IVfsQueries>());
        builder.Services.AddScoped(_ => Substitute.For<IAuthorizationService>());
        await using var application = builder.Build();
        application.MapLayoutEndpoints();
        var pattern = method == "GET" ? "/layouts/images/{id:guid}" : "/layouts/images";
        var route = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().Single(endpoint => endpoint.RoutePattern.RawText == pattern);
        Assert.Equal(policy, route.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Contains(method, route.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods);
    }

    [Fact]
    public async Task PublicRead_ExcludesDeletedLayouts()
    {
        var service = Substitute.For<ILayoutService>();
        service.Read(Arg.Any<CancellationToken>()).Returns(Configuration());
        var result = await LayoutEndpoints.Get(service, CancellationToken.None, Catalog, EnabledAvailability);
        var value = Assert.IsType<LayoutConfiguration>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
        Assert.Single(value.Layouts);
        Assert.False(value.Layouts[0].Deleted);
    }

    [Fact]
    public async Task PublicReadSelectsLocaleFallbackAndRemovesHiddenAssignments()
    {
        var service = Substitute.For<ILayoutService>();
        service.Read(Arg.Any<CancellationToken>()).Returns(new LayoutConfiguration
        {
            DefaultLayout = "unavailable",
            Layouts = [new SiteLayout { Id = "neutral" }, new SiteLayout { Id = "localized", Locale = "hu-HU" },
                new SiteLayout { Id = "deleted", Deleted = true }],
            Assignments = [new("/visible", "localized"), new("/hidden", "deleted")]
        });
        var http = new DefaultHttpContext();
        http.Items[Behind.Core.WebApi.Middleware.ContentLocaleMiddleware.Header] = "hu-HU";
        var result = await LayoutEndpoints.Get(service, default, Catalog, EnabledAvailability, http);
        var value = Assert.IsType<LayoutConfiguration>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
        Assert.Equal("localized", value.DefaultLayout);
        Assert.Equal(["neutral", "localized"], value.Layouts.Select(layout => layout.Id));
        Assert.Equal("/visible", Assert.Single(value.Assignments).Route);

        service.Read(Arg.Any<CancellationToken>()).Returns(new LayoutConfiguration { Layouts = [] });
        result = await LayoutEndpoints.Get(service, default, Catalog, EnabledAvailability, http);
        Assert.Equal("", Assert.IsType<LayoutConfiguration>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value).DefaultLayout);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task PublicRead_FiltersModuleWidgetsWithoutChangingStoredPlacements(bool enabled, int count)
    {
        var service = Substitute.For<ILayoutService>();
        var configuration = new LayoutConfiguration
        {
            Layouts = [new SiteLayout
            {
                Sections = [new LayoutSection { Widgets = [new() { Type = "core.content" }, new() { Type = "notes.feed" }] }]
            }]
        };
        service.Read(Arg.Any<CancellationToken>()).Returns(configuration);
        var availability = new ModuleAvailability(new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Backend:Modules:notes"] = enabled.ToString() }).Build());
        var result = await LayoutEndpoints.Get(service, default, NotesModule.Catalog, availability, new DefaultHttpContext());
        var value = Assert.IsType<LayoutConfiguration>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
        Assert.Equal(count, Assert.Single(Assert.Single(value.Layouts).Sections).Widgets.Count);
        Assert.Equal(2, Assert.Single(Assert.Single(configuration.Layouts).Sections).Widgets.Count);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task Manage_RequiresDeveloperGrantForDeletedLayouts(bool developer, int expected)
    {
        var context = new DefaultHttpContext();
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant)
            .Returns(developer ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        var service = Substitute.For<ILayoutService>();
        service.Read(Arg.Any<CancellationToken>()).Returns(Configuration());
        var result = await LayoutEndpoints.Manage(context, authorization, service, CancellationToken.None);
        var value = Assert.IsType<LayoutConfiguration>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
        Assert.Equal(expected, value.Layouts.Count);
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task ReadOnlyConfiguration_NeverWrites()
    {
        var service = Substitute.For<ILayoutService>();
        var result = await LayoutEndpoints.Save(
            new LayoutConfiguration(), new DefaultHttpContext(), Substitute.For<IAuthorizationService>(), service,
            Options.Create(new SecurityConfiguration { ReadOnlyConfiguration = true }),
            NullLogger<LayoutService>.Instance, Substitute.For<IVfsCommands>(), CancellationToken.None);
        Assert.Equal(403, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await service.DidNotReceive().Save(Arg.Any<LayoutConfiguration>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("invalid", 400)]
    [InlineData("conflict", 409)]
    [InlineData("forbidden", 403)]
    public async Task FailedSave_UsesExplicitStatus(string error, int status)
    {
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant)
            .Returns(AuthorizationResult.Failed());
        var service = Substitute.For<ILayoutService>();
        service.Save(Arg.Any<LayoutConfiguration>(), false, Arg.Any<CancellationToken>())
            .Returns(new LayoutSaveResult(Some(error), None));
        var result = await LayoutEndpoints.Save(
            new LayoutConfiguration(), new DefaultHttpContext(), authorization, service,
            Options.Create(new SecurityConfiguration()), NullLogger<LayoutService>.Instance, Substitute.For<IVfsCommands>(), CancellationToken.None);
        Assert.Equal(status, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task Save_AttachesCustomWidgetAndBadgeImagesToTheLayoutConfiguration()
    {
        var image = Guid.NewGuid();
        var unused = Guid.NewGuid();
        var badgeImage = Guid.NewGuid();
        var configuration = new LayoutConfiguration
        {
            Layouts = [new SiteLayout
            {
                Badges = [new LayoutBadge { Text = "Funding", Image = $"/layouts/images/{badgeImage}" }],
                Sections = [new LayoutSection
                {
                    Widgets =
                    [
                        new LayoutWidget { Type = "core.custom", Content = $"""<img src="/layouts/images/{image}">""" },
                        new LayoutWidget { Type = "core.content", Content = $"""<img src="/layouts/images/{unused}">""" }
                    ]
                }]
            }]
        };
        var service = Substitute.For<ILayoutService>();
        service.Save(configuration, false, Arg.Any<CancellationToken>()).Returns(new LayoutSaveResult(None, Some(configuration)));
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant)
            .Returns(AuthorizationResult.Failed());
        var files = Substitute.For<IVfsCommands>();

        await LayoutEndpoints.Save(
            configuration, new DefaultHttpContext(), authorization, service,
            Options.Create(new SecurityConfiguration()), NullLogger<LayoutService>.Instance, files, CancellationToken.None);

        await files.Received(1).Attach(VfsTypes.Layouts, LayoutConfiguration.ImagesKey,
            Arg.Is<IReadOnlyCollection<Guid>>(keys => keys.Count == 2 && keys.Contains(image) && keys.Contains(badgeImage)), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SaveValidatesAndNormalizesLayoutLocales()
    {
        var file = Substitute.For<IFileInfo>();
        file.Name.Returns("en-US.json");
        file.CreateReadStream().Returns(_ => new MemoryStream("{}"u8.ToArray()));
        var contents = Substitute.For<IDirectoryContents>();
        contents.GetEnumerator().Returns(_ => ((IEnumerable<IFileInfo>)[file]).GetEnumerator());
        var provider = Substitute.For<IFileProvider>();
        provider.GetDirectoryContents(LocaleCatalog.Directory).Returns(contents);
        var locales = new LocaleCatalog(provider);
        var service = Substitute.For<ILayoutService>();
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant)
            .Returns(AuthorizationResult.Failed());
        var request = new LayoutConfiguration { Layouts = [new SiteLayout { Locale = "fr-FR" }] };
        async Task<IResult> Save(LayoutConfiguration input) => await LayoutEndpoints.Save(
            input, new DefaultHttpContext(), authorization, service, Options.Create(new SecurityConfiguration()),
            NullLogger<LayoutService>.Instance, Substitute.For<IVfsCommands>(), default, locales);
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Save(request)).StatusCode);
        await service.DidNotReceiveWithAnyArgs().Save(default!, default, default);
        var normalized = request with { Layouts = [new SiteLayout { Locale = "en-US" }] };
        service.Save(Arg.Any<LayoutConfiguration>(), false, Arg.Any<CancellationToken>())
            .Returns(new LayoutSaveResult(None, Some(normalized)));
        await Save(request with { Layouts = [new SiteLayout { Locale = "EN-us" }] });
        await service.Received(1).Save(Arg.Is<LayoutConfiguration>(value =>
            value.Layouts.Single().Locale == "en-US"), false, default);
    }
}
