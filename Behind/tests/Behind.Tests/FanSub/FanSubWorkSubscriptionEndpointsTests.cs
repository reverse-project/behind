using Behind.Common;
using Behind.Common.WebApi;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.WebApi.Endpoints;
using Behind.Web.Database.Sqlite;
using Behind.Web.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubWorkSubscriptionEndpointsTests
{
    [Fact]
    public async Task EmptyWorkIdIsMissingWhenSubscribingAndSuccessfulWhenUnsubscribing()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new WebContextSqlite(
            new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection).Options,
            WebToolsModules.Catalog);
        await context.Database.EnsureCreatedAsync();
        var identity = Substitute.For<IModuleIdentity>();
        var subscriptions = new FanSubWorkSubscriptions(context);
        var http = new DefaultHttpContext();
        identity.UserId(http).Returns(Some(Guid.NewGuid()));

        Assert.IsType<NotFound>(await FanSubWorkSubscriptionEndpoints.Get(
            Guid.Empty, http, identity, context, subscriptions));
        Assert.IsType<NotFound>(await FanSubWorkSubscriptionEndpoints.Add(
            Guid.Empty, http, identity, subscriptions));
        Assert.IsType<NoContent>(await FanSubWorkSubscriptionEndpoints.Remove(
            Guid.Empty, http, identity, subscriptions));
        await Assert.ThrowsAsync<ArgumentException>(
            () => subscriptions.Set(Guid.Empty, Guid.Empty, false));
    }
}
