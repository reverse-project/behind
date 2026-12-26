using Behind.Common.Database.Modules;
using Behind.Common.WebApi.ContentLinks;
using Behind.Core.Database;
using Behind.Core.WebApi.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Behind.Tests.CoreWebApi.Endpoints;

public sealed class NewsThanksEndpointsTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeProvider Clock = new FixedTimeProvider(Now);
    private static readonly Guid NewsId = Guid.NewGuid();
    private static readonly Guid ReleaseId = Guid.NewGuid();
    private static readonly Guid SessionId = Guid.NewGuid();
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly ContentLinkTargetInfo Release = new(
        new ContentLinkTarget("fansub", "release", ReleaseId, 4),
        "Published translation",
        "/fansub/read/release");

    private static INewsQueries NewsQueries(bool found = true)
    {
        var queries = Substitute.For<INewsQueries>();
        queries.Find(NewsId, Now, Arg.Any<CancellationToken>())
            .Returns(found
                ? Some(new INewsQueries.NewsDetail(
                    new VersionedKey<Guid>(NewsId, 1),
                    "Translation",
                    "",
                    "",
                    "Ada",
                    None,
                    None,
                    None,
                    false,
                    None,
                    None))
                : None);
        return queries;
    }

    private static IContentLinks ContentLinks(bool hasRelease = true)
    {
        var links = Substitute.For<IContentLinks>();
        links.Resolve("core", "news", Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(new Dictionary<Guid, IReadOnlyList<ContentLinkTargetInfo>>
            {
                [NewsId] = hasRelease ? [Release] : []
            });
        return links;
    }

    [Fact]
    public async Task List_ResolvesOnlyPublicReleaseAndReturnsPublicThankers()
    {
        var thanks = Substitute.For<INewsThankQueries>();
        thanks.Count(NewsId, ReleaseId, 4, Arg.Any<CancellationToken>()).Returns(1);
        thanks.ListUsers(NewsId, ReleaseId, 4, 1, 20, Arg.Any<CancellationToken>()).Returns([UserId]);
        thanks.HasThanked(NewsId, ReleaseId, 4, UserId, Arg.Any<CancellationToken>()).Returns(true);
        var users = Substitute.For<IModuleUsers>();
        users.Find(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([new IModuleUsers.Profile(UserId, "Ada", None)]);
        var response = await NewsThanksEndpoints.List(
            NewsId,
            SessionTestHelper.SignedIn(SessionId),
            NewsQueries(),
            ContentLinks(),
            thanks,
            users,
            SessionTestHelper.SessionQueries(SessionId, UserId),
            Clock);

        var body = Assert.IsType<JsonHttpResult<NewsThanksResponse>>(response).Value!;
        Assert.Equal(Release, body.Release);
        Assert.Equal("Ada", Assert.Single(body.Thankers.Items).DisplayName);
        Assert.True(body.HasThanked);
    }

    [Fact]
    public async Task Thank_RequiresAValidSignedInSession()
    {
        var thanks = Substitute.For<INewsThankQueries>();

        var response = await NewsThanksEndpoints.Thank(
            NewsId,
            new DefaultHttpContext(),
            NewsQueries(),
            ContentLinks(),
            thanks,
            SessionTestHelper.SessionQueries(SessionId, UserId),
            Clock);

        Assert.IsType<UnauthorizedHttpResult>(response);
        await thanks.DidNotReceiveWithAnyArgs().Add(default, default, default, default, default);
    }

    [Fact]
    public async Task Thank_StoresTheExactPublishedReleaseForTheCurrentUser()
    {
        var thanks = Substitute.For<INewsThankQueries>();

        var response = await NewsThanksEndpoints.Thank(
            NewsId,
            SessionTestHelper.SignedIn(SessionId),
            NewsQueries(),
            ContentLinks(),
            thanks,
            SessionTestHelper.SessionQueries(SessionId, UserId),
            Clock);

        Assert.IsType<NoContent>(response);
        await thanks.Received(1).Add(NewsId, ReleaseId, 4, UserId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Thank_RejectsNewsWithoutACurrentPublishedRelease()
    {
        var thanks = Substitute.For<INewsThankQueries>();

        var response = await NewsThanksEndpoints.Thank(
            NewsId,
            SessionTestHelper.SignedIn(SessionId),
            NewsQueries(),
            ContentLinks(false),
            thanks,
            SessionTestHelper.SessionQueries(SessionId, UserId),
            Clock);

        Assert.IsType<NotFound>(response);
        await thanks.DidNotReceiveWithAnyArgs().Add(default, default, default, default, default);
    }

    [Fact]
    public async Task MissingNewsCannotBeListedOrThanked()
    {
        var thanks = Substitute.For<INewsThankQueries>();
        var links = ContentLinks();
        var sessions = SessionTestHelper.SessionQueries(SessionId, UserId);
        var http = SessionTestHelper.SignedIn(SessionId);

        Assert.IsType<NotFound>(await NewsThanksEndpoints.List(NewsId, http, NewsQueries(false), links,
            thanks, Substitute.For<IModuleUsers>(), sessions, Clock));
        Assert.IsType<NotFound>(await NewsThanksEndpoints.Thank(NewsId, http, NewsQueries(false), links,
            thanks, sessions, Clock));
        await links.DidNotReceiveWithAnyArgs().Resolve(default!, default!, default!, default);
        await thanks.DidNotReceiveWithAnyArgs().Add(default, default, default, default, default);
    }
}
