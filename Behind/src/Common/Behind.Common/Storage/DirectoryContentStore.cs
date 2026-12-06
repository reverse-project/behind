using static Behind.Common.FunctionalExtensions;

namespace Behind.Common.Storage;

public sealed class DirectoryContentStore : IContentStore
{
    private readonly string _root;

    public DirectoryContentStore(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);

        _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
    }

    public async Task Write(string key, byte[] content, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);

        var path = Resolve(key);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        try
        {
            await File.WriteAllBytesAsync(temporary, content, cancellationToken);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public async Task<Option<byte[]>> Read(string key, CancellationToken cancellationToken = default)
    {
        try
        {
            return Some(await File.ReadAllBytesAsync(Resolve(key), cancellationToken));
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return None;
        }
    }

    public async Task<Option<byte[]>> Read(string key, int maximumBytes, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await using var input = new FileStream(Resolve(key), FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            if (input.Length > maximumBytes)
            {
                throw new ContentSizeLimitExceededException();
            }
            using var output = new MemoryStream();
            var buffer = new byte[(int)Math.Min(81920L, (long)maximumBytes + 1)];
            while (true)
            {
                var remaining = (long)maximumBytes - output.Length + 1;
                var read = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, remaining)), cancellationToken);
                if (read == 0)
                {
                    return Some(output.ToArray());
                }
                if (output.Length + read > maximumBytes)
                {
                    throw new ContentSizeLimitExceededException();
                }
                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return None;
        }
    }

    public Task Delete(string key, CancellationToken cancellationToken = default)
    {
        var path = Resolve(key);
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            File.Delete(path);
        }
        catch (DirectoryNotFoundException)
        {
        }

        return Task.CompletedTask;
    }

    public async Task Copy(string key, string newKey, CancellationToken cancellationToken = default)
    {
        var source = Resolve(key);
        var target = Resolve(newKey);
        var temporary = $"{target}.{Guid.NewGuid():N}.tmp";
        cancellationToken.ThrowIfCancellationRequested();

        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write,
                             FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                await input.CopyToAsync(output, cancellationToken);
                await output.FlushAsync(cancellationToken);
            }
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public Task Move(string key, string newKey, CancellationToken cancellationToken = default)
    {
        var source = Resolve(key);
        var target = Resolve(newKey);

        if (File.Exists(source))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Move(source, target, overwrite: true);
        }

        return Task.CompletedTask;
    }

    public IEnumerable<string> Keys(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_root);
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };
        foreach (var path in Directory.EnumerateFiles(_root, "*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            yield return Path.GetRelativePath(_root, path).Replace(Path.DirectorySeparatorChar, '/');
        }
    }

    private string Resolve(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        var path = Path.GetFullPath(Path.Combine(_root, key));

        return path.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? path
            : throw new ArgumentException("The key must stay inside the content directory.", nameof(key));
    }
}
