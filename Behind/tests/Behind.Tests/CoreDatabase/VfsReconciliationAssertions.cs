using Behind.Common.Storage;
using Behind.Core.Database;
using Behind.Core.Database.Commands;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.CoreDatabase;

internal static class VfsReconciliationAssertions
{
    public static async Task Run(AbstractCoreContext context)
    {
        var root = Path.Combine(Path.GetTempPath(), $"behind-vfs-reconcile-{Guid.NewGuid():N}");
        try
        {
            var store = new DirectoryContentStore(root);
            var commands = new VfsCommands(context, store);
            var cleanup = new VfsReconciler(context, store);
            var file = await commands.Add(new IVfsCommands.Upload(VfsTypes.Sites, "file.txt", "text/plain", [1, 2]));
            var parent = Guid.NewGuid();
            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                await commands.Attach(VfsTypes.Sites, parent, [file]);
                await transaction.RollbackAsync();
            }
            context.ChangeTracker.Clear();
            Assert.NotEqual(None, await store.Read($"{VfsTypes.Sites}/{file:D}"));
            Assert.NotEqual(None, await store.Read($"{VfsTypes.Sites}/{parent:D}/{file:D}"));
            Assert.Equal(1, (await cleanup.Run()).Removed);
            Assert.Equal(None, await store.Read($"{VfsTypes.Sites}/{parent:D}/{file:D}"));

            var temporary = $"{VfsTypes.Sites}/{file:D}.{Guid.NewGuid():N}.tmp";
            await store.Write(temporary, [4]);
            var wrongType = $"Other/{file:D}";
            await store.Write(wrongType, [5]);
            Assert.Equal(2, (await cleanup.Run()).Removed);
            Assert.Equal(None, await store.Read(temporary));
            Assert.Equal(None, await store.Read(wrongType));
            Assert.NotEqual(None, await store.Read($"{VfsTypes.Sites}/{file:D}"));

            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                await commands.Delete([file]);
                await transaction.RollbackAsync();
            }
            context.ChangeTracker.Clear();
            Assert.Equal(0, (await cleanup.Run()).Removed);
            Assert.NotEqual(None, await store.Read($"{VfsTypes.Sites}/{file:D}"));

            Guid abandoned;
            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                abandoned = await commands.Add(new IVfsCommands.Upload(VfsTypes.Sites, "abandoned", "text/plain", [3]));
                await transaction.RollbackAsync();
            }
            context.ChangeTracker.Clear();
            await store.Write("unrecognized", [7]);
            var first = await cleanup.Run();
            Assert.Equal(1, first.Removed);
            Assert.Equal(1, first.Unrecognized);
            Assert.Equal(None, await store.Read($"{VfsTypes.Sites}/{abandoned:D}"));

            await commands.Delete([file]);
            var second = await cleanup.Run();
            Assert.Equal(1, second.Removed);
            Assert.Equal(1, second.Unrecognized);
            Assert.Equal(None, await store.Read($"{VfsTypes.Sites}/{file:D}"));
            Assert.Equal(None, await store.Read($"{VfsTypes.Sites}/{parent:D}/{file:D}"));
            Assert.Equal(new byte[] { 7 }, (await store.Read("unrecognized")).Match(() => [], value => value));
            Assert.Equal(0, (await cleanup.Run()).Removed);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    public static async Task ConcurrentUpload(Func<AbstractCoreContext> createContext)
    {
        var root = Path.Combine(Path.GetTempPath(), $"behind-vfs-concurrent-{Guid.NewGuid():N}");
        try
        {
            var store = new DirectoryContentStore(root);
            foreach (var commit in new[] { true, false })
            {
                await using var writer = createContext();
                await using var transaction = await writer.Database.BeginTransactionAsync();
                var file = await new VfsCommands(writer, store)
                    .Add(new IVfsCommands.Upload(VfsTypes.Sites, "file.txt", "text/plain", [1]));
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var cleanup = Task.Run(async () =>
                {
                    await using var context = createContext();
                    started.SetResult();
                    return await new VfsReconciler(context, store).Run();
                });
                await started.Task;
                Assert.NotSame(cleanup, await Task.WhenAny(cleanup, Task.Delay(200)));
                if (commit)
                {
                    await transaction.CommitAsync();
                }
                else
                {
                    await transaction.RollbackAsync();
                }
                await cleanup.WaitAsync(TimeSpan.FromSeconds(10));
                var content = await store.Read($"{VfsTypes.Sites}/{file:D}");
                if (commit)
                {
                    Assert.NotEqual(None, content);
                }
                else
                {
                    Assert.Equal(None, content);
                }
            }
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }
}
