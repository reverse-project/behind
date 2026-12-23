using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.Database.Commands;

public sealed class ModuleFiles(AbstractCoreContext context, IVfsCommands commands, IVfsQueries queries) : IModuleFiles
{
    public Task<Guid> Add(IModuleFiles.Upload upload, CancellationToken cancellationToken = default) =>
        commands.Add(
            new IVfsCommands.Upload(upload.Type, upload.FileName, upload.ContentType, upload.Content),
            cancellationToken);

    public Task Attach(
        string type,
        Guid parentId,
        IReadOnlyCollection<Guid> keys,
        CancellationToken cancellationToken = default) =>
        commands.Attach(type, parentId, keys, cancellationToken);

    public Task DeleteScoped(string type, Guid parentId, CancellationToken cancellationToken = default) =>
        commands.DeleteScoped(type, parentId, cancellationToken);

    public Task<bool> DeleteScopedFile(string type, Guid parentId, Guid key, CancellationToken cancellationToken = default) =>
        commands.DeleteScopedFile(type, parentId, key, cancellationToken);

    public Task<bool> DeleteUnscopedFile(string type, Guid key, CancellationToken cancellationToken = default) =>
        commands.DeleteUnscopedFile(type, key, cancellationToken);

    public Task<bool> Exists(string type, Guid key, CancellationToken cancellationToken = default) =>
        context.VfsFiles.InTypes([type]).OfKey(key).AnyAsync(cancellationToken);

    public async Task<Option<IModuleFiles.FileContent>> Open(
        string type,
        Guid key,
        CancellationToken cancellationToken = default) =>
        (await queries.Open([type], key, cancellationToken))
        .Map(content => new IModuleFiles.FileContent(content.File.ContentType, content.Bytes));

    public async Task<PagedResult<IModuleFiles.FileMetadata>> ListScoped(
        string type,
        Guid parentId,
        Flipper flipper,
        CancellationToken cancellationToken = default)
    {
        var source = context.VfsFiles;
        var scoped = source.LatestOf(source)
            .Where(file => file.Type == type
                           && EF.Property<Guid?>(file, VfsFileConfiguration.ParentIdProperty) == parentId);
        var total = await scoped.LongCountAsync(cancellationToken);
        var files = await flipper.Apply(scoped.OrderBy(file => file.FileName)
                .ThenBy(file => EF.Property<Guid>(file, VersionedColumns.Key)))
            .ToFilesAsync(cancellationToken);

        return flipper.ToPage(total, files.Select(Metadata).ToArray());
    }

    public async Task<Option<IModuleFiles.FileMetadata>> GetScoped(
        string type,
        Guid parentId,
        Guid key,
        CancellationToken cancellationToken = default)
    {
        var source = context.VfsFiles;
        var files = await source.OfKey(key).LatestOf(source)
            .Where(file => file.Type == type
                           && EF.Property<Guid?>(file, VfsFileConfiguration.ParentIdProperty) == parentId)
            .ToFilesAsync(cancellationToken);
        return files.Head().Map(Metadata);
    }

    public async Task<Option<IModuleFiles.FileContent>> OpenScoped(
        string type,
        Guid parentId,
        Guid key,
        CancellationToken cancellationToken = default) =>
        (await queries.OpenScoped(type, parentId, key, cancellationToken))
        .Map(content => new IModuleFiles.FileContent(content.File.ContentType, content.Bytes));

    public async Task<Option<IModuleFiles.FileContent>> OpenScoped(
        string type,
        Guid parentId,
        Guid key,
        int maximumBytes,
        CancellationToken cancellationToken = default) =>
        (await queries.OpenScoped(type, parentId, key, maximumBytes, cancellationToken))
        .Map(content => new IModuleFiles.FileContent(content.File.ContentType, content.Bytes));

    private static IModuleFiles.FileMetadata Metadata(VfsFileVersion file) =>
        new(file.Id.Key, file.Id.Version, file.FileName, file.ContentType, file.Length);
}
