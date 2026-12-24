using System.Collections.Concurrent;
using Behind.Common.Database.Modules;
using Behind.Common.Storage;

namespace Behind.Tests.Helpers;

public sealed class FakeModuleFiles : IModuleFiles
{
    private readonly ConcurrentDictionary<(string Type, Guid Key), IModuleFiles.FileContent> _files = new();
    private readonly ConcurrentDictionary<(string Type, Guid Key), IModuleFiles.FileMetadata> _metadata = new();
    private readonly ConcurrentDictionary<(string Type, Guid Key), Guid> _parents = new();
    private readonly ConcurrentQueue<(string Type, Guid ParentId, IReadOnlyCollection<Guid> Keys)> _attached = new();

    public IReadOnlyList<(string Type, Guid ParentId, IReadOnlyCollection<Guid> Keys)> Attached => _attached.ToList();

    public Task<Guid> Add(IModuleFiles.Upload upload, CancellationToken cancellationToken = default)
    {
        var key = Guid.CreateVersion7();
        _files[(upload.Type, key)] = new IModuleFiles.FileContent(upload.ContentType, upload.Content);
        _metadata[(upload.Type, key)] = new IModuleFiles.FileMetadata(key, 1, upload.FileName, upload.ContentType, upload.Content.LongLength);

        return Task.FromResult(key);
    }

    public Task Attach(
        string type,
        Guid parentId,
        IReadOnlyCollection<Guid> keys,
        CancellationToken cancellationToken = default)
    {
        _attached.Enqueue((type, parentId, keys));
        foreach (var key in keys)
        {
            if (_files.ContainsKey((type, key)) && _parents.TryAdd((type, key), parentId))
            {
                _metadata.AddOrUpdate((type, key), _ => throw new InvalidOperationException(),
                    (_, metadata) => metadata with { Version = metadata.Version + 1 });
            }
        }

        return Task.CompletedTask;
    }

    public Task DeleteScoped(string type, Guid parentId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        foreach (var key in _parents.Where(pair => pair.Key.Type == type && pair.Value == parentId)
                     .Select(pair => pair.Key).ToArray())
        {
            _parents.TryRemove(key, out _);
            _metadata.TryRemove(key, out _);
            _files.TryRemove(key, out _);
        }
        return Task.CompletedTask;
    }

    public Task<bool> DeleteScopedFile(string type, Guid parentId, Guid key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_parents.TryGetValue((type, key), out var parent) || parent != parentId)
        {
            return Task.FromResult(false);
        }
        _parents.TryRemove((type, key), out _);
        _metadata.TryRemove((type, key), out _);
        _files.TryRemove((type, key), out _);
        return Task.FromResult(true);
    }

    public Task<bool> DeleteUnscopedFile(string type, Guid key, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var file = (type, key);
        if (!_files.ContainsKey(file) || _parents.ContainsKey(file))
        {
            return Task.FromResult(false);
        }
        _metadata.TryRemove(file, out _);
        _files.TryRemove(file, out _);
        return Task.FromResult(true);
    }

    public Task<bool> Exists(string type, Guid key, CancellationToken cancellationToken = default) =>
        Task.FromResult(_files.ContainsKey((type, key)));

    public Task<Option<IModuleFiles.FileContent>> Open(
        string type,
        Guid key,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(
            _files.TryGetValue((type, key), out var content)
                ? Some(content)
                : None);

    public Task<PagedResult<IModuleFiles.FileMetadata>> ListScoped(
        string type,
        Guid parentId,
        Flipper flipper,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var files = _metadata.Where(pair => pair.Key.Type == type
                && _parents.TryGetValue(pair.Key, out var parent) && parent == parentId)
            .Select(pair => pair.Value).OrderBy(file => file.FileName, StringComparer.Ordinal).ThenBy(file => file.Id)
            .ToArray();
        return Task.FromResult(flipper.ToPage(files.LongLength, files.Skip(flipper.Skip).Take(flipper.Size).ToArray()));
    }

    public Task<Option<IModuleFiles.FileContent>> OpenScoped(
        string type,
        Guid parentId,
        Guid key,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _parents.TryGetValue((type, key), out var parent) && parent == parentId
            ? Open(type, key, cancellationToken)
            : Task.FromResult<Option<IModuleFiles.FileContent>>(None);
    }

    public Task<Option<IModuleFiles.FileMetadata>> GetScoped(
        string type,
        Guid parentId,
        Guid key,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(
            _parents.TryGetValue((type, key), out var parent) && parent == parentId
                && _metadata.TryGetValue((type, key), out var metadata)
                ? Some(metadata)
                : None);
    }

    public async Task<Option<IModuleFiles.FileContent>> OpenScoped(
        string type,
        Guid parentId,
        Guid key,
        int maximumBytes,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximumBytes);
        var content = await OpenScoped(type, parentId, key, cancellationToken);
        return content.Map(value => value.Bytes.Length > maximumBytes
            ? throw new ContentSizeLimitExceededException()
            : value);
    }
}
