using System.Security.Claims;
using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.ContentLinks;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi.ContentLinks;
using Behind.FanSub.WebApi.Endpoints;
using Behind.FanSub.WebApi.Profile;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubFavouriteEndpointsTests
{
    [Fact]
    public async Task MutationsRequireIdentityAndOnlyAddVisibleTargets()
    {
        var favourites = Substitute.For<IFanSubFavourites>();
        var identity = Substitute.For<IModuleIdentity>();
        var http = new DefaultHttpContext();
        var userId = Guid.NewGuid();
        var targetId = Guid.NewGuid();
        identity.UserId(http).Returns(None);
        Assert.IsType<UnauthorizedHttpResult>(await FanSubFavouriteEndpoints.Add(
            "ip", targetId, http, identity, favourites));
        await favourites.DidNotReceive().Add(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid>(),
            Arg.Any<CancellationToken>());

        identity.UserId(http).Returns(Some(userId));
        Assert.IsType<NotFound>(await FanSubFavouriteEndpoints.Add(
            "invalid", targetId, http, identity, favourites));
        Assert.IsType<NotFound>(await FanSubFavouriteEndpoints.Add(
            "ip", targetId, http, identity, favourites));
        favourites.IsVisible("ip", targetId, Arg.Any<CancellationToken>()).Returns(true);
        Assert.IsType<NoContent>(await FanSubFavouriteEndpoints.Add(
            "ip", targetId, http, identity, favourites));
        await favourites.Received(1).Add(userId, "ip", targetId, Arg.Any<CancellationToken>());
        Assert.IsType<NoContent>(await FanSubFavouriteEndpoints.Remove(
            "ip", targetId, http, identity, favourites));
        await favourites.Received(1).Remove(userId, "ip", targetId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PropertyLikersArePublicPagedAndRequireAVisibleProperty()
    {
        var propertyId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var favourites = Substitute.For<IFanSubFavourites>();
        var users = Substitute.For<IModuleUsers>();
        var http = new DefaultHttpContext();
        Assert.IsType<NotFound>(await FanSubFavouriteEndpoints.ListPropertyUsers(
            propertyId, http, favourites, users));
        favourites.IsVisible("ip", propertyId, Arg.Any<CancellationToken>()).Returns(true);
        favourites.CountForProperty(propertyId, Arg.Any<CancellationToken>()).Returns(25);
        favourites.ListPropertyUsers(propertyId, 20, 20, Arg.Any<CancellationToken>()).Returns([userId]);
        users.Find(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([new IModuleUsers.Profile(userId, "Example", None)]);
        var response = Assert.IsType<JsonHttpResult<FanSubLikersResponse>>(
            await FanSubFavouriteEndpoints.ListPropertyUsers(propertyId, http, favourites, users, 2));
        Assert.Equal(25, response.Value!.Users.Total);
        Assert.Equal(2, response.Value.Users.Page);
        Assert.Equal(userId, Assert.Single(response.Value.Users.Items).UserId);
    }

    [Fact]
    public async Task ProfileFavouritesRequireCatalogReadAndOnlyShowExplicitTargets()
    {
        var favourites = Substitute.For<IFanSubFavourites>();
        var authorization = Substitute.For<IAuthorizationService>();
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var userId = Guid.NewGuid();
        var propertyId = Guid.NewGuid();
        var releaseId = Guid.NewGuid();
        favourites.ListForUser(userId, Arg.Any<CancellationToken>()).Returns([
            new FanSubFavouriteListing(FanSubFavouriteKinds.IntellectualProperty, propertyId, "IP", propertyId, "IP", null, None),
            new FanSubFavouriteListing(FanSubFavouriteKinds.Work, Guid.NewGuid(), "Series", propertyId, "IP", null, Some(releaseId)),
            new FanSubFavouriteListing(FanSubFavouriteKinds.WorkUnit, Guid.NewGuid(), "Episode", propertyId, "IP", "Series", Some(releaseId))
        ]);
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(),
                FanSubModuleNames.CatalogReadGrant)
            .Returns(AuthorizationResult.Failed());
        var provider = new FanSubFavouriteProfileSectionProvider(favourites, http, authorization);
        Assert.Empty(await provider.GetSections(userId, default));
        await favourites.DidNotReceive().ListForUser(Arg.Any<Guid>(), Arg.Any<CancellationToken>());

        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(),
                FanSubModuleNames.CatalogReadGrant)
            .Returns(AuthorizationResult.Success());
        var sections = await provider.GetSections(userId, default);
        Assert.Equal(["fansub.favourites.properties", "fansub.favourites.works", "fansub.favourites.units"],
            sections.Select(section => section.TitleKey));
        Assert.Equal($"#/fansub/catalog/{propertyId}", Assert.Single(sections[0].Items).Url);
        Assert.Equal("IP - Series - Episode", Assert.Single(sections[2].Items).Title);
        Assert.Equal($"#/fansub/reader/{releaseId}", Assert.Single(sections[2].Items).Url);
    }

    [Fact]
    public async Task ContentLinkResolutionAndSearchRequireReadGrantForEachTargetKind()
    {
        var catalog = Substitute.For<IFanSubCatalogQueries>();
        var authorization = Substitute.For<IAuthorizationService>();
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var provider = new FanSubContentLinkProvider(catalog, http, authorization);
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(),
                FanSubModuleNames.CatalogReadGrant)
            .Returns(AuthorizationResult.Failed());
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(),
                FanSubModuleNames.TranslationReadGrant)
            .Returns(AuthorizationResult.Failed());

        Assert.Empty(await provider.Resolve([
            new ContentLinkTarget(
                FanSubModuleNames.Key,
                FanSubContentLinkProvider.IntellectualPropertyKind,
                Guid.NewGuid()),
            new ContentLinkTarget(
                FanSubModuleNames.Key,
                FanSubContentLinkProvider.ReleaseKind,
                Guid.NewGuid(),
                1)
        ], default));
        Assert.Empty(await provider.Search(FanSubContentLinkProvider.IntellectualPropertyKind, "catalog", 20, default));
        Assert.Empty(await provider.Search(FanSubContentLinkProvider.ReleaseKind, "release", 20, default));

        await authorization.Received(2).AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(),
            FanSubModuleNames.CatalogReadGrant);
        await authorization.Received(2).AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(),
            FanSubModuleNames.TranslationReadGrant);
        await catalog.DidNotReceive().ResolvePublicIntellectualProperties(
            Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
        await catalog.DidNotReceive().ResolvePublicReleases(
            Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
        await catalog.DidNotReceive().SearchPublicIntellectualProperties(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        await catalog.DidNotReceive().SearchPublicReleases(
            Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());

        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(),
                FanSubModuleNames.CatalogReadGrant)
            .Returns(AuthorizationResult.Success());
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(),
                FanSubModuleNames.TranslationReadGrant)
            .Returns(AuthorizationResult.Success());
        catalog.SearchPublicIntellectualProperties("catalog", 20, Arg.Any<CancellationToken>())
            .Returns([]);
        catalog.SearchPublicReleases("release", 20, Arg.Any<CancellationToken>())
            .Returns([]);
        Assert.Empty(await provider.Search(FanSubContentLinkProvider.IntellectualPropertyKind, "catalog", 20, default));
        Assert.Empty(await provider.Search(FanSubContentLinkProvider.ReleaseKind, "release", 20, default));
        await catalog.Received(1).SearchPublicIntellectualProperties("catalog", 20, Arg.Any<CancellationToken>());
        await catalog.Received(1).SearchPublicReleases("release", 20, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ProfileSectionsRequireCatalogReadBeforeLoadingProfile()
    {
        var profiles = Substitute.For<IFanSubProfileQueries>();
        var authorization = Substitute.For<IAuthorizationService>();
        var http = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(),
                FanSubModuleNames.CatalogReadGrant)
            .Returns(AuthorizationResult.Failed());

        var provider = new FanSubProfileSectionProvider(profiles, http, authorization);
        Assert.Empty(await provider.GetSections(Guid.NewGuid(), default));

        await authorization.Received(1).AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(),
            FanSubModuleNames.CatalogReadGrant);
        await profiles.DidNotReceive().Find(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }
}
