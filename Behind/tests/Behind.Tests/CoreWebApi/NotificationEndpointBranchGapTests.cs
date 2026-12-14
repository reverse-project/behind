using Behind.Common;
using Behind.Common.WebApi;
using Behind.Core.WebApi;
using Behind.Core.WebApi.Endpoints;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace Behind.Tests.CoreWebApi;

public sealed class NotificationEndpointBranchGapTests
{
    private static IModuleIdentity Identity(Option<Guid> userId)
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Task.FromResult(userId));
        return identity;
    }

    private static IConfiguration Settings(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(item => item.Key, item => (string?)item.Value)).Build();

    private static int Status(IResult result) => Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode!.Value;

    [Fact]
    public async Task ListChecksAuthenticationConfigurationAndQueryBeforeReadingTheInbox()
    {
        var user = Guid.NewGuid();
        var missingUser = new DefaultHttpContext();
        Assert.Equal(401, Status(await NotificationEndpoints.List(
            missingUser, Identity(None), null!, Settings(), folder: "invalid")));
        Assert.Equal("no-store", missingUser.Response.Headers.CacheControl);

        Assert.Equal(404, Status(await NotificationEndpoints.List(
            new DefaultHttpContext(), Identity(Some(user)), null!,
            Settings(("Backend:Notifications:Enabled", "false")))));
        Assert.Equal(400, Status(await NotificationEndpoints.List(
            new DefaultHttpContext(), Identity(Some(user)), null!,
            Settings(("Backend:Notifications:PollIntervalSeconds", "0")))));
        Assert.Equal(400, Status(await NotificationEndpoints.List(
            new DefaultHttpContext(), Identity(Some(user)), null!, Settings(), folder: "sent")));
        Assert.Equal(400, Status(await NotificationEndpoints.List(
            new DefaultHttpContext(), Identity(Some(user)), null!, Settings(), page: 0)));
        Assert.Equal(400, Status(await NotificationEndpoints.List(
            new DefaultHttpContext(), Identity(Some(user)), null!, Settings(), pageSize: 101)));
        Assert.Equal(400, Status(await NotificationEndpoints.List(
            new DefaultHttpContext(), Identity(Some(user)), null!,
            Settings(("Backend:Notifications:PageSize", "50"), ("Backend:Notifications:MaxPageSize", "20")))));
    }

    [Fact]
    public async Task ActionChecksAuthenticationConfigurationAndVersionBeforeChangingInbox()
    {
        var id = Guid.NewGuid();
        var absentContext = new DefaultHttpContext();
        absentContext.Request.Path = "/notifications/id/read";
        Assert.Equal(401, Status(await NotificationEndpoints.Action(
            id, new(0), absentContext, Identity(None), null!, Settings())));
        Assert.Equal("no-store", absentContext.Response.Headers.CacheControl);

        var context = new DefaultHttpContext();
        context.Request.Path = "/notifications/id/read";
        Assert.Equal(404, Status(await NotificationEndpoints.Action(
            id, new(0), context, Identity(Some(Guid.NewGuid())), null!,
            Settings(("Backend:Notifications:Enabled", "false")))));
        Assert.Equal(400, Status(await NotificationEndpoints.Action(
            id, new(0), context, Identity(Some(Guid.NewGuid())), null!,
            Settings(("Backend:Notifications:PollIntervalSeconds", "0")))));
        Assert.Equal(400, Status(await NotificationEndpoints.Action(
            id, new(-1), context, Identity(Some(Guid.NewGuid())), null!, Settings())));
    }
}
