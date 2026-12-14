using System.Reflection;
using Behind.Common.Storage;

namespace Behind.Tests.Common;

public sealed class DirectoryContentStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Directory.GetCurrentDirectory(), $"behind-store-{Guid.NewGuid():N}");

    private static readonly Action<string, Action<string>> CreateDirectoryDurably =
        typeof(DirectoryContentStore).GetMethod("CreateDirectoryDurably", BindingFlags.NonPublic | BindingFlags.Static,
            [typeof(string), typeof(Action<string>)])!.CreateDelegate<Action<string, Action<string>>>();

    private DirectoryContentStore Store => new(_root);

    private static byte[]? Bytes(Option<byte[]> content) => content.Match<byte[]?>(() => null, bytes => bytes);

    [Fact]
    public async Task BoundedRead_ExactLimitAcrossMultipleBuffersPreservesAllBytes()
    {
        var content = Enumerable.Range(0, 163_841).Select(index => (byte)(index % 251)).ToArray();
        await Store.Write("large", content);

        Assert.Equal(content, Bytes(await Store.Read("large", content.Length)));
        await Assert.ThrowsAsync<ContentSizeLimitExceededException>(() => Store.Read("large", content.Length - 1));
    }

    [Fact]
    public async Task Keys_CancellationBetweenItemsStopsEnumeration()
    {
        await Store.Write("first", [1]);
        await Store.Write("second", [2]);
        using var cancellation = new CancellationTokenSource();
        using var keys = Store.Keys(cancellation.Token).GetEnumerator();
        Assert.True(keys.MoveNext());
        cancellation.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => keys.MoveNext());
        Assert.Equal(new[] { "first", "second" }, Store.Keys().Order());
    }

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    [Fact]
    public async Task Write_ThenRead_RoundTripsTheContentInNestedKeys()
    {
        byte[] content = [1, 2, 3];

        await Store.Write("ab/file-1", content);

        Assert.Equal(content, Bytes(await Store.Read("ab/file-1")));
        Assert.True(File.Exists(Path.Combine(_root, "ab", "file-1")));
    }

    [Fact]
    public async Task ContentOperations_CreateMissingDirectoryAncestorsBeforeReturning()
    {
        await Store.Write("write/deep/file", [1]);
        await Store.Copy("write/deep/file", "copy/nested/file");
        await Store.Move("copy/nested/file", "move/nested/file");

        Assert.True(File.Exists(Path.Combine(_root, "write", "deep", "file")));
        Assert.True(File.Exists(Path.Combine(_root, "move", "nested", "file")));
        Assert.False(File.Exists(Path.Combine(_root, "copy", "nested", "file")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DirectoryCreation_SynchronizesEveryAncestorEvenWhenAlreadyCreatedByAnotherHost(bool alreadyExists)
    {
        var directory = Path.Combine(_root, "new", "nested");
        if (alreadyExists)
        {
            Directory.CreateDirectory(directory);
        }
        var synchronized = new List<string>();

        CreateDirectoryDurably(directory, synchronized.Add);

        Assert.True(Directory.Exists(directory));
        Assert.Equal(directory, synchronized[0]);
        Assert.Equal(Path.Combine(_root, "new"), synchronized[1]);
        Assert.Equal(_root, synchronized[2]);
        Assert.Contains(Directory.GetCurrentDirectory(), synchronized);
        Assert.Equal(Path.GetPathRoot(directory), synchronized[^1]);
        Assert.Equal(synchronized.Count, synchronized.Distinct(StringComparer.Ordinal).Count());
        for (var index = 1; index < synchronized.Count; index++)
        {
            Assert.Equal(Path.GetDirectoryName(synchronized[index - 1]), synchronized[index]);
        }
    }

    [Fact]
    public void DirectoryCreation_RetriesSynchronizationAfterAnEarlierHostFailed()
    {
        var directory = Path.Combine(_root, "new", "nested");
        var failedParent = Path.Combine(_root, "new");
        Assert.Throws<IOException>(() => CreateDirectoryDurably(directory, ancestor =>
        {
            if (ancestor == failedParent)
            {
                throw new IOException("Synchronization failed.");
            }
        }));
        var synchronized = new List<string>();

        CreateDirectoryDurably(directory, synchronized.Add);

        Assert.Contains(failedParent, synchronized);
        Assert.Contains(_root, synchronized);
        Assert.Equal(Path.GetPathRoot(directory), synchronized[^1]);
    }

    [Fact]
    public async Task Write_ReplacesExistingContentAndLeavesNoTemporaryFiles()
    {
        await Store.Write("a/file", [1]);
        await Store.Write("a/file", [2, 2]);

        Assert.Equal(new byte[] { 2, 2 }, Bytes(await Store.Read("a/file")));
        Assert.Single(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Write_CancelledDoesNotReplaceExistingContentOrLeaveTemporaryFiles()
    {
        await Store.Write("a/file", [1]);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Store.Write("a/file", [2, 2], cancelled.Token));

        Assert.Equal(new byte[] { 1 }, Bytes(await Store.Read("a/file")));
        Assert.Single(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Write_CancelledFirstWriteLeavesNoTemporaryFile()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Store.Write("new/nested/file", [1], cancelled.Token));

        Assert.Empty(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Read_MissingKey_ReturnsNone()
    {
        Assert.Equal(None, await Store.Read("missing/file"));

        await Store.Write("here/file", [1]);

        Assert.Equal(None, await Store.Read("here/other"));
    }

    [Fact]
    public async Task BoundedRead_EnforcesActualContentSizeAndHandlesEmptyOrMissingFiles()
    {
        await Store.Write("file", [1, 2, 3]);
        await Store.Write("empty", []);
        Assert.Equal(new byte[] { 1, 2, 3 }, Bytes(await Store.Read("file", 3)));
        await Assert.ThrowsAsync<ContentSizeLimitExceededException>(() => Store.Read("file", 2));
        Assert.Empty(Bytes(await Store.Read("empty", 0))!);
        Assert.Equal(None, await Store.Read("missing", 0));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Store.Read("missing", -1));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store.Read("file", 3, cancelled.Token));
    }

    [Fact]
    public async Task Delete_RemovesTheContentAndIgnoresMissingKeys()
    {
        await Store.Write("a/file", [1]);

        await Store.Delete("a/file");
        await Store.Delete("a/file");
        await Store.Delete("never/existed");

        Assert.Equal(None, await Store.Read("a/file"));
    }

    [Fact]
    public async Task Delete_ReportsCancellationAndInvalidTargets()
    {
        await Store.Write("a/file", [1]);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store.Delete("a/file", cancelled.Token));
        Assert.NotEqual(None, await Store.Read("a/file"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Store.Delete("a"));
    }

    [Fact]
    public async Task Keys_DoesNotFollowSymbolicLinks()
    {
        await Store.Write("a/file", [1]);
        File.CreateSymbolicLink(Path.Combine(_root, "file-link"), Path.Combine(_root, "a", "file"));
        Directory.CreateSymbolicLink(Path.Combine(_root, "directory-link"), Path.Combine(_root, "a"));
        Assert.Equal(new[] { "a/file" }, Store.Keys().ToArray());
    }

    [Fact]
    public async Task Copy_PreservesSourceAndReplacesTarget()
    {
        await Store.Write("Sites/file", [1, 2]);
        await Store.Write("Sites/parent/file", [3]);

        await Store.Copy("Sites/file", "Sites/parent/file");

        Assert.Equal(new byte[] { 1, 2 }, Bytes(await Store.Read("Sites/file")));
        Assert.Equal(new byte[] { 1, 2 }, Bytes(await Store.Read("Sites/parent/file")));
        Assert.Equal(2, Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Count());
    }

    [Fact]
    public async Task Copy_MissingOrCancelledSourceDoesNotReplaceTarget()
    {
        await Store.Write("target/file", [3]);
        await Assert.ThrowsAnyAsync<IOException>(() => Store.Copy("missing", "target/file"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store.Copy("missing", "target/file", cancelled.Token));
        Assert.Equal(new byte[] { 3 }, Bytes(await Store.Read("target/file")));
        Assert.Single(Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WriteOrCopy_DirectoryDestinationFailsAndCleansUpTemporaryFile(bool copy)
    {
        await Store.Write("source", [1, 2]);
        Directory.CreateDirectory(Path.Combine(_root, "destination"));

        if (copy)
        {
            await Assert.ThrowsAnyAsync<IOException>(() => Store.Copy("source", "destination"));
        }
        else
        {
            await Assert.ThrowsAnyAsync<IOException>(() => Store.Write("destination", [3]));
        }

        Assert.True(Directory.Exists(Path.Combine(_root, "destination")));
        Assert.Equal(new byte[] { 1, 2 }, Bytes(await Store.Read("source")));
        Assert.Equal(new[] { "source" }, Store.Keys());
    }

    [Fact]
    public async Task Keys_EnumeratesNestedFilesAndHonorsCancellation()
    {
        await Store.Write("a/file", [1]);
        await Store.Write("b/parent/file", [2]);
        Assert.Equal(new[] { "a/file", "b/parent/file" }, Store.Keys().Order(StringComparer.Ordinal));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => Store.Keys(cancelled.Token).ToArray());
    }

    [Fact]
    public void Keys_CreatesMissingRootAndReturnsNoKeys()
    {
        Assert.False(Directory.Exists(_root));

        Assert.Empty(Store.Keys());

        Assert.True(Directory.Exists(_root));
    }

    [Fact]
    public async Task Move_RelocatesTheContentAndCreatesTheTargetFolders()
    {
        await Store.Write("Sites/file", [1, 2]);

        await Store.Move("Sites/file", "Sites/parent/file");

        Assert.Equal(None, await Store.Read("Sites/file"));
        Assert.Equal(new byte[] { 1, 2 }, Bytes(await Store.Read("Sites/parent/file")));
    }

    [Fact]
    public async Task Move_MissingSource_DoesNothing()
    {
        await Store.Move("missing", "somewhere/else");

        Assert.Equal(None, await Store.Read("somewhere/else"));
    }

    [Fact]
    public async Task Move_MissingSourceDoesNotReplaceExistingDestination()
    {
        await Store.Write("destination", [3]);

        await Store.Move("missing/source", "destination");

        Assert.Equal(new byte[] { 3 }, Bytes(await Store.Read("destination")));
    }

    [Fact]
    public async Task Move_ExistingDestinationIsReplaced()
    {
        await Store.Write("source", [1]);
        await Store.Write("destination", [2]);

        await Store.Move("source", "destination");

        Assert.Equal(None, await Store.Read("source"));
        Assert.Equal(new byte[] { 1 }, Bytes(await Store.Read("destination")));
    }

    [Fact]
    public async Task Move_DirectoryDestinationFailsWithoutRemovingSource()
    {
        await Store.Write("source", [1]);
        Directory.CreateDirectory(Path.Combine(_root, "destination"));

        await Assert.ThrowsAnyAsync<IOException>(() => Store.Move("source", "destination"));

        Assert.Equal(new byte[] { 1 }, Bytes(await Store.Read("source")));
        Assert.True(Directory.Exists(Path.Combine(_root, "destination")));
    }

    [Fact]
    public async Task Move_CancelledDoesNotRelocateContent()
    {
        await Store.Write("Sites/file", [1, 2]);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Store.Move("Sites/file", "Sites/parent/file", cancelled.Token));

        Assert.Equal(new byte[] { 1, 2 }, Bytes(await Store.Read("Sites/file")));
        Assert.Equal(None, await Store.Read("Sites/parent/file"));
    }

    [Fact]
    public async Task Move_OutsideTheRoot_IsRejected()
    {
        await Store.Write("a/file", [1]);

        await Assert.ThrowsAsync<ArgumentException>(() => Store.Move("a/file", "../escape"));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.Move("../escape", "a/other"));
    }

    [Theory]
    [InlineData("../escape")]
    [InlineData("a/../../escape")]
    [InlineData("/etc/passwd")]
    public async Task Keys_OutsideTheRoot_AreRejected(string key)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Store.Write(key, [1]));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.Read(key));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.Read(key, 1));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.Delete(key));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.Copy("source", key));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.Copy(key, "target"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task EmptyKeys_AreRejected(string key)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Store.Write(key, [1]));
    }

    [Fact]
    public async Task Write_NullContent_Throws()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => Store.Write("a/file", null!));
    }

    [Fact]
    public async Task Operations_NullKeys_Throw()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => Store.Write(null!, [1]));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Store.Read(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Store.Read(null!, 1));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Store.Delete(null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Store.Move(null!, "target"));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Store.Move("source", null!));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Store.Copy(null!, "target"));
        await Assert.ThrowsAsync<ArgumentNullException>(() => Store.Copy("source", null!));
    }

    [Theory]
    [InlineData(".")]
    [InlineData("nested/..")]
    public async Task Operations_RejectKeysResolvingToRoot(string key)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Store.Read(key));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.Read(key, 0));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.Write(key, []));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.Delete(key));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.Copy(key, "target"));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.Move("source", key));
    }

    [Fact]
    public async Task BoundedRead_ValidatesLimitBeforeKeyAndCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Store.Read(null!, -1, cancellation.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store.Read(null!, 0, cancellation.Token));
    }

    [Fact]
    public async Task BoundedRead_NullKeyIsRejectedAfterValidLimit()
    {
        await Assert.ThrowsAsync<ArgumentNullException>(() => Store.Read(null!, 0));
    }

    [Fact]
    public async Task BoundedRead_MissingFileAndDirectory_ReturnNone()
    {
        Directory.CreateDirectory(Path.Combine(_root, "existing"));

        Assert.Equal(None, await Store.Read("existing/missing", 10));
        Assert.Equal(None, await Store.Read("missing/file", 10));
    }

    [Fact]
    public async Task BoundedRead_MaximumIntegerLimitDoesNotOverflowAndInvalidLimitsAreRejected()
    {
        await Store.Write("file", [1, 2]);

        Assert.Equal(new byte[] { 1, 2 }, Bytes(await Store.Read("file", int.MaxValue)));
        Assert.Equal(None, await Store.Read("missing/file", int.MaxValue));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Store.Read("file", -1));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Store.Read("missing/file", 0, cancellation.Token));
    }

    [Fact]
    public void Constructor_NullRoot_Throws()
    {
        Assert.Throws<ArgumentNullException>(() => new DirectoryContentStore(null!));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Constructor_EmptyRoot_Throws(string root)
    {
        Assert.Throws<ArgumentException>(() => new DirectoryContentStore(root));
    }

    [Fact]
    public async Task Stores_WithTheSameRoot_ShareTheirContent()
    {
        await new DirectoryContentStore(_root).Write("a/file", [9]);

        Assert.Equal(new byte[] { 9 }, Bytes(await new DirectoryContentStore(_root + "/").Read("a/file")));
    }
}
