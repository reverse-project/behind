namespace Behind.Core.Database;

public interface IVfsCommands
{
    public sealed record Upload(string Type, string FileName, string ContentType, byte[] Content);

    Task<Guid> Add(Upload upload, CancellationToken cancellationToken = default);

    Task Attach(
        string type,
        Guid parentId,
        IReadOnlyCollection<Guid> keys,
        CancellationToken cancellationToken = default);

    Task DeleteScoped(string type, Guid parentId, CancellationToken cancellationToken = default);

    Task<bool> DeleteScopedFile(string type, Guid parentId, Guid key, CancellationToken cancellationToken = default);

    Task<bool> DeleteUnscopedFile(string type, Guid key, CancellationToken cancellationToken = default);

    Task Delete(IReadOnlyCollection<Guid> keys, CancellationToken cancellationToken = default);
}
