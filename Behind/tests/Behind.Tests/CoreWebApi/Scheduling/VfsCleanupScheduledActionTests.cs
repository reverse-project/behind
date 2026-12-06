using System.Security.Claims;
using Behind.Common.Storage;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.WebApi.Scheduling;
using Behind.Tests.CoreDatabase;

namespace Behind.Tests.CoreWebApi.Scheduling;

public sealed class VfsCleanupScheduledActionTests
{
    [Fact]
    public async Task Run_RemovesOrphansAndReportsResults()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateContext();
        var store = Substitute.For<IContentStore>();
        var key = $"Sites/{Guid.NewGuid():D}";
        store.Keys(Arg.Any<CancellationToken>()).Returns([key, "unknown"]);
        var action = new VfsCleanupScheduledAction(new VfsReconciler(context, store));
        var invocation = new ScheduledActionInvocation(Guid.NewGuid(), "Cleanup", DateTimeOffset.UtcNow, new Dictionary<string, string>());

        Assert.Equal("core.vfs-cleanup", action.Descriptor.Key);
        Assert.Empty(action.Descriptor.Parameters);
        Assert.Equal(None, await action.Validate(new ClaimsPrincipal(), invocation.Parameters, CancellationToken.None));
        var result = await action.Run(invocation, CancellationToken.None);
        Assert.True(result.Succeeded);
        Assert.Equal("Examined 2 VFS files, removed 1, and left 1 unrecognized paths.", result.Summary);
        await store.Received(1).Delete(key, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Run_PropagatesDeleteFailureForRetry()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateContext();
        var store = Substitute.For<IContentStore>();
        var key = $"Sites/{Guid.NewGuid():D}";
        store.Keys(Arg.Any<CancellationToken>()).Returns([key]);
        store.Delete(key, Arg.Any<CancellationToken>()).Returns<Task>(_ => throw new IOException("storage failure"));
        var action = new VfsCleanupScheduledAction(new VfsReconciler(context, store));
        var invocation = new ScheduledActionInvocation(Guid.NewGuid(), "Cleanup", DateTimeOffset.UtcNow, new Dictionary<string, string>());

        await Assert.ThrowsAsync<IOException>(() => action.Run(invocation, CancellationToken.None));
    }
}
