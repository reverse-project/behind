using Behind.Common.WebApi.ContentLinks;
using Behind.Core.Database;
using Behind.Core.WebApi.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using NSubstitute;

namespace Behind.Tests.CoreWebApi.Endpoints;

public sealed class EndpointBranchGapTests
{
    [Theory]
    [InlineData(null, true, true, true)]
    [InlineData("invalid", true, true, true)]
    [InlineData("valid", false, true, true)]
    [InlineData("valid", true, false, true)]
    [InlineData("valid", true, true, false)]
    public async Task NewsSaveLinksRejectsInvalidTargetsAndInactiveNews(
        string? kind,
        bool validKind,
        bool active,
        bool replaceSucceeds)
    {
        var queries = Substitute.For<INewsQueries>();
        var links = Substitute.For<IContentLinks>();
        var http = new DefaultHttpContext();
        queries.IsActive(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(active);
        links.Replace(Arg.Any<ContentLinkOwner>(), Arg.Any<ContentLinkTarget[]>(), Arg.Any<CancellationToken>())
            .Returns(replaceSucceeds);

        ContentLinkTarget[]? targets = kind is null
            ? null
            : [new ContentLinkTarget(
                validKind ? "fansub" : "core",
                kind == "invalid" ? "article" : "release",
                Guid.NewGuid(),
                1)];
        var result = await NewsEndpoints.SaveLinks(
            Guid.NewGuid(),
            new NewsEndpoints.SaveNewsLinksRequest(targets),
            http,
            queries,
            links);

        if (targets is null || kind == "invalid" || !validKind)
        {
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(result);
            Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        }
        else if (!active)
        {
            Assert.IsType<NotFound>(result);
        }
        else
        {
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(result);
            Assert.Equal(replaceSucceeds ? 204 : 409,
                Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        }
    }

    [Theory]
    [InlineData(null, "news", "query", false)]
    [InlineData("core", null, "query", false)]
    [InlineData("core", "news", null, false)]
    [InlineData("core", "news", " ", false)]
    [InlineData("core", "news", "query", true)]
    public async Task ContentLinkSearchValidatesInputAndReturnsJson(
        string? moduleKey,
        string? resourceKind,
        string? query,
        bool valid)
    {
        var links = Substitute.For<IContentLinks>();
        links.Search(
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<string>(),
            Arg.Any<int>(),
            Arg.Any<CancellationToken>())
            .Returns([
                new ContentLinkTargetInfo(
                    new ContentLinkTarget("core", "news", Guid.NewGuid()),
                    "Result",
                    "/news/result")
            ]);
        var http = new DefaultHttpContext();

        var result = await ContentLinkEndpoints.SearchTargets(
            http,
            links,
            moduleKey,
            resourceKind,
            query,
            valid ? 25 : null);

        if (!valid)
        {
            Assert.IsType<BadRequest>(result);
        }
        else
        {
            Assert.IsType<JsonHttpResult<IReadOnlyList<ContentLinkTargetInfo>>>(result);
        }
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }
}
