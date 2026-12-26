using Behind.Common.Database.Modules;
using Behind.Common.Storage;
using Behind.Core.Database;
using Behind.Core.Database.Commands;
using Behind.Core.Database.Postgres;
using Behind.Core.Database.Queries;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;

namespace Behind.Tests.CoreDatabase;

public sealed class ModuleFilesScopedTests
{
    [Fact]
    public async Task ScopedOperationsOnSqlite()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateContext();
        await ScopedVfsAssertions.Run(context);
    }
}

[Trait("Category", "Integration")]
public sealed class ModuleFilesScopedPostgresIntegrationTests
{
    [Fact]
    public async Task ScopedOperationsOnPostgres()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = PostgresTestContainer.Builder(image).WithLabel("behind.test", "scoped-vfs").Build();
        await postgres.StartAsync();
        await using var context = new CoreContextPostgres(
            new DbContextOptionsBuilder<CoreContextPostgres>().UseNpgsql(postgres.GetConnectionString()).Options);
        await context.Database.EnsureCreatedAsync();
        await ScopedVfsAssertions.Run(context);
    }
}

internal static class ScopedVfsAssertions
{
    public static async Task Run(AbstractCoreContext context)
    {
        const string type = "ModuleFiles";
        const string otherType = "OtherFiles";
        var parent = Guid.NewGuid();
        var otherParent = Guid.NewGuid();
        var current = Guid.NewGuid();
        var second = Guid.NewGuid();
        var movedParent = Guid.NewGuid();
        var movedType = Guid.NewGuid();
        var unattached = Guid.NewGuid();
        Add(context, current, 1, type, parent, "old.txt");
        Add(context, current, 2, type, parent, "a.txt", "text/new", 3);
        Add(context, second, 1, type, parent, "b.txt");
        Add(context, movedParent, 1, type, parent, "leak-parent.txt");
        Add(context, movedParent, 2, type, otherParent, "elsewhere.txt");
        Add(context, movedType, 1, type, parent, "leak-type.txt");
        Add(context, movedType, 2, otherType, parent, "other.txt");
        Add(context, unattached, 1, type, parent, "formerly-attached.txt");
        Add(context, unattached, 2, type, null, "unattached.txt");
        await context.SaveChangesAsync();

        var store = Substitute.For<IContentStore>();
        store.Read(Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Option<byte[]>>(Some(new byte[] { 1, 2, 3 })));
        var files = new ModuleFiles(context, new VfsCommands(context, store), new VfsQueries(context, store));
        var first = await files.ListScoped(type, parent, new Flipper(1, 1));
        var next = await files.ListScoped(type, parent, new Flipper(2, 1));
        Assert.Equal((2, 1, 2, 1), (first.Total, first.Page, first.PageCount, first.PageSize));
        var metadata = Assert.Single(first.Results.Match(() => [], rows => rows.ToList()));
        Assert.Equal(new IModuleFiles.FileMetadata(current, 2, "a.txt", "text/new", 3), metadata);
        Assert.Equal(second, Assert.Single(next.Results.Match(() => [], rows => rows.ToList())).Id);
        Assert.Equal(0, (await files.ListScoped(type, Guid.NewGuid(), new Flipper(1, 10))).Total);
        Assert.Equal(movedParent, Assert.Single((await files.ListScoped(type, otherParent, new Flipper(1, 10)))
            .Results.Match(() => [], rows => rows.ToList())).Id);
        Assert.Equal(movedType, Assert.Single((await files.ListScoped(otherType, parent, new Flipper(1, 10)))
            .Results.Match(() => [], rows => rows.ToList())).Id);
        Assert.Equal(metadata, (await files.GetScoped(type, parent, current))
            .Match(() => throw new InvalidOperationException(), value => value));
        Assert.Equal(None, await files.GetScoped(type, parent, movedParent));
        Assert.Equal(None, await files.GetScoped(type, parent, movedType));
        Assert.Equal(None, await files.GetScoped(type, otherParent, current));
        Assert.Equal(None, await files.GetScoped(type, parent, unattached));
        Assert.Equal(None, await files.GetScoped(type, parent, Guid.NewGuid()));
        await store.DidNotReceive().Read(Arg.Any<string>(), Arg.Any<CancellationToken>());
        await store.DidNotReceive().Read(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());

        var content = (await files.OpenScoped(type, parent, current))
            .Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal("text/new", content.ContentType);
        Assert.Equal(new byte[] { 1, 2, 3 }, content.Bytes);
        await store.Received(1).Read($"{type}/{parent:D}/{current:D}", Arg.Any<CancellationToken>());
        Assert.Equal(None, await files.OpenScoped(type, parent, movedParent));
        Assert.Equal(None, await files.OpenScoped(type, parent, movedType));
        Assert.Equal(None, await files.OpenScoped(otherType, parent, current));
        Assert.Equal(None, await files.OpenScoped(type, otherParent, current));
        Assert.Equal(None, await files.OpenScoped(type, parent, unattached));
        Assert.Equal(None, await files.OpenScoped(type, parent, Guid.NewGuid()));
        await store.Received(1).Read(Arg.Any<string>(), Arg.Any<CancellationToken>());

        var queries = new VfsQueries(context, store);
        Assert.Equal(None, await queries.OpenScoped(type, parent, Guid.Empty));
        await using (var transaction = await context.Database.BeginTransactionAsync())
        {
            var inTransaction = await queries.OpenScoped(type, parent, current);
            Assert.NotEqual(None, inTransaction);
            Assert.Same(transaction, context.Database.CurrentTransaction);
            await transaction.RollbackAsync();
        }

        store.Read($"{type}/{parent:D}/{second:D}", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Option<byte[]>>(None));
        Assert.Equal(None, await files.OpenScoped(type, parent, second));
        Assert.Equal(second, (await files.GetScoped(type, parent, second))
            .Match(() => throw new InvalidOperationException(), value => value.Id));
        store.Read(Arg.Any<string>(), 3, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Option<byte[]>>(Some(new byte[] { 1, 2, 3 })));
        var bounded = (await files.OpenScoped(type, parent, current, 3))
            .Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal(new byte[] { 1, 2, 3 }, bounded.Bytes);
        Assert.Equal("text/new", bounded.ContentType);
        Assert.Equal(None, await files.OpenScoped(type, parent, movedParent, 3));
        Assert.Equal(None, await files.OpenScoped(type, parent, movedType, 3));
        await store.Received(1).Read(Arg.Any<string>(), 3, Arg.Any<CancellationToken>());
        store.Read(Arg.Any<string>(), 2, Arg.Any<CancellationToken>())
            .Returns<Task<Option<byte[]>>>(_ => throw new ContentSizeLimitExceededException());
        await Assert.ThrowsAsync<ContentSizeLimitExceededException>(() => files.OpenScoped(type, parent, current, 2));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => files.OpenScoped(type, parent, current, -1));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            files.ListScoped(type, parent, new Flipper(1, 10), cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            files.GetScoped(type, parent, current, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            files.OpenScoped(type, parent, current, cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            files.OpenScoped(type, parent, current, 3, cancelled.Token));

        Assert.False(await files.DeleteScopedFile(type, parent, movedParent));
        Assert.False(await files.DeleteScopedFile(type, parent, movedType));
        Assert.False(await files.DeleteScopedFile(type, parent, unattached));
        Assert.False(await files.DeleteScopedFile(otherType, parent, current));
        Assert.False(await files.DeleteScopedFile(type, otherParent, current));
        Assert.False(await files.DeleteScopedFile(type, parent, Guid.NewGuid()));
        Assert.Equal(2, await context.VfsFiles.OfKey(movedParent).CountAsync());
        Assert.Equal(2, await context.VfsFiles.OfKey(movedType).CountAsync());
        Assert.Equal(2, await context.VfsFiles.OfKey(unattached).CountAsync());
        Assert.Equal(2, await context.VfsFiles.OfKey(current).CountAsync());
        Assert.False(await files.DeleteUnscopedFile(type, current));
        Assert.False(await files.DeleteUnscopedFile(otherType, unattached));

        await using (var transaction = await context.Database.BeginTransactionAsync(
                         System.Data.IsolationLevel.Serializable))
        {
            Assert.True(await files.DeleteScopedFile(type, parent, current));
            Assert.Empty(await context.VfsFiles.OfKey(current).ToListAsync());
            await transaction.RollbackAsync();
        }
        context.ChangeTracker.Clear();
        Assert.Equal(2, await context.VfsFiles.OfKey(current).CountAsync());
        Assert.True(await files.DeleteScopedFile(type, parent, current));
        Assert.Empty(await context.VfsFiles.OfKey(current).ToListAsync());
        Assert.False(await files.DeleteScopedFile(type, parent, current));
        Assert.Equal(1, await context.VfsFiles.OfKey(second).CountAsync());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            files.DeleteScopedFile(type, parent, second, cancelled.Token));

        if (context.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
        {
            await using var weak = await context.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted);
            await Assert.ThrowsAsync<InvalidOperationException>(() => files.DeleteScopedFile(type, parent, second));
            await weak.RollbackAsync();
        }

        var rollback = Guid.NewGuid();
        Add(context, rollback, 1, type, parent, "rollback.txt");
        await context.SaveChangesAsync();
        await using (var transaction = await context.Database.BeginTransactionAsync(
                         System.Data.IsolationLevel.Serializable))
        {
            await files.DeleteScoped(type, parent);
            await transaction.RollbackAsync();
        }
        context.ChangeTracker.Clear();
        Assert.Equal(1, await context.VfsFiles.OfKey(rollback).CountAsync());

        await files.DeleteScoped(type, parent);
        Assert.Empty(await context.VfsFiles.OfKey(current).ToListAsync());
        Assert.Empty(await context.VfsFiles.OfKey(second).ToListAsync());
        Assert.Empty(await context.VfsFiles.OfKey(rollback).ToListAsync());
        Assert.Equal(2, await context.VfsFiles.OfKey(movedParent).CountAsync());
        Assert.Equal(2, await context.VfsFiles.OfKey(movedType).CountAsync());
        Assert.Equal(2, await context.VfsFiles.OfKey(unattached).CountAsync());
        Assert.True(await files.DeleteScopedFile(type, otherParent, movedParent));
        Assert.True(await files.DeleteScopedFile(otherType, parent, movedType));
        Assert.Empty(await context.VfsFiles.OfKey(movedParent).ToListAsync());
        Assert.Empty(await context.VfsFiles.OfKey(movedType).ToListAsync());
        Assert.True(await files.DeleteUnscopedFile(type, unattached));
        Assert.Empty(await context.VfsFiles.OfKey(unattached).ToListAsync());
        await store.DidNotReceive().Delete(Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    private static void Add(
        AbstractCoreContext context, Guid key, long version, string type, Guid? parent, string name,
        string contentType = "text/plain", long length = 1)
    {
        var file = new VfsFile(type, name, contentType, length);
        context.AddVfsFile(file, parent.ToOption());
        context.Entry(file).StampVersionedKey(key, version);
    }
}
