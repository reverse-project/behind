namespace Behind.Common.Database.Modules;

public interface IModuleFiles
{
    public const int MaxFileNameLength = 200;
    public const int MaxContentTypeLength = 100;

    public sealed record Upload(string Type, string FileName, string ContentType, byte[] Content);

    public sealed record FileContent(string ContentType, byte[] Bytes);

    public sealed record FileMetadata(Guid Id, long Version, string FileName, string ContentType, long Length);

    Task<Guid> Add(Upload upload, CancellationToken cancellationToken = default);

    Task Attach(
        string type,
        Guid parentId,
        IReadOnlyCollection<Guid> keys,
        CancellationToken cancellationToken = default);

    Task DeleteScoped(string type, Guid parentId, CancellationToken cancellationToken = default);

    Task<bool> DeleteScopedFile(string type, Guid parentId, Guid key, CancellationToken cancellationToken = default);

    Task<bool> DeleteUnscopedFile(string type, Guid key, CancellationToken cancellationToken = default);

    Task<bool> Exists(string type, Guid key, CancellationToken cancellationToken = default);

    Task<Option<FileContent>> Open(string type, Guid key, CancellationToken cancellationToken = default);

    Task<PagedResult<FileMetadata>> ListScoped(
        string type,
        Guid parentId,
        Flipper flipper,
        CancellationToken cancellationToken = default);

    Task<Option<FileMetadata>> GetScoped(
        string type,
        Guid parentId,
        Guid key,
        CancellationToken cancellationToken = default);

    Task<Option<FileContent>> OpenScoped(
        string type,
        Guid parentId,
        Guid key,
        CancellationToken cancellationToken = default);

    Task<Option<FileContent>> OpenScoped(
        string type,
        Guid parentId,
        Guid key,
        int maximumBytes,
        CancellationToken cancellationToken = default);
}
