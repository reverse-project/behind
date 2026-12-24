using Behind.Common;
using Behind.Common.WebApi.ContentLinks;
using Behind.FanSub.Common;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubWorkNewsEndpointsTests
{
    [Fact]
    public async Task PublicLinksRequireAVisibleWorkWithinTheRequestedProperty()
    {
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var catalog = Substitute.For<IFanSubCatalogQueries>();
        var links = Substitute.For<IContentLinks>();
        var context = new DefaultHttpContext();
        Assert.IsType<NotFound>(await FanSubWorkNewsEndpoints.ListPublic(propertyId, workId, context, catalog, links));
        await links.DidNotReceive().Resolve(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());

        catalog.FindPublicIntellectualPropertyCatalog(propertyId, Arg.Any<CancellationToken>())
            .Returns(Some(new PublicIntellectualPropertyCatalogListing(
                new IntellectualPropertyListing(propertyId, 1, "IP", "", null, false), [], [],
                [new PublicCatalogWorkListing("Work", "", WorkKind.Manga, [], [], [], [], [], Id: workId)])));
        var category = new ContentLinkTargetInfo(
            new ContentLinkTarget("core", "news-category", Guid.NewGuid()), "News", "#/news?category=group");
        links.Resolve(FanSubModuleNames.Key, "work-news-groups", Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, IReadOnlyList<ContentLinkTargetInfo>> { [workId] = [category] });

        var result = Assert.IsType<JsonHttpResult<IReadOnlyList<ContentLinkTargetInfo>>>(
            await FanSubWorkNewsEndpoints.ListPublic(propertyId, workId, context, catalog, links));
        Assert.Equal(category, Assert.Single(result.Value!));
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task ManagedLinksRejectWrongOwnersAndPreserveTargetIdentity()
    {
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var categoryId = Guid.NewGuid();
        var catalog = Substitute.For<IFanSubCatalogQueries>();
        catalog.FindWork(workId, Arg.Any<CancellationToken>()).Returns(Some(
            new WorkListing(workId, 1, propertyId, "IP", "Work", "", WorkKind.Manga, false)));
        var links = Substitute.For<IContentLinks>();
        var context = new DefaultHttpContext();

        Assert.IsType<NotFound>(await FanSubWorkNewsEndpoints.Add(
            Guid.NewGuid(), workId, categoryId, context, catalog, links));
        await links.DidNotReceive().Add(
            Arg.Any<ContentLinkOwner>(), Arg.Any<ContentLinkTarget>(), Arg.Any<CancellationToken>());

        var owner = new ContentLinkOwner(FanSubModuleNames.Key, "work-news-groups", workId);
        var target = new ContentLinkTarget("core", "news-category", categoryId);
        links.Add(owner, target, Arg.Any<CancellationToken>()).Returns(true);
        links.Remove(owner, target, Arg.Any<CancellationToken>()).Returns(true);
        Assert.IsType<NoContent>(await FanSubWorkNewsEndpoints.Add(
            propertyId, workId, categoryId, context, catalog, links));
        Assert.IsType<NoContent>(await FanSubWorkNewsEndpoints.Remove(
            propertyId, workId, categoryId, context, catalog, links));
        await links.Received(1).Add(owner, target, context.RequestAborted);
        await links.Received(1).Remove(owner, target, context.RequestAborted);
    }
}
