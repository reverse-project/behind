using System.Data;
using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Database;

public sealed class ChatStore(AbstractCoreContext context, TimeProvider timeProvider, ILogger<ChatStore> logger) : IChatStore
{
    private IQueryable<ChatMessage> Latest =>
        context.ChatMessages.LatestOf(context.ChatMessages);

    private IQueryable<Row> Rows =>
        Latest.Select(message => new Row
        {
            Id = EF.Property<Guid>(message, VersionedColumns.Key),
            Version = EF.Property<long>(message, VersionedColumns.Version),
            AuthorId = EF.Property<Guid>(message, ChatMessageConfiguration.AuthorIdProperty),
            Text = message.Text,
            ReplyToId = EF.Property<Guid?>(message, ChatMessageConfiguration.ReplyToIdProperty),
            IsAnonymous = message.IsAnonymous,
            CreatedAt = context.AuditLogEntries
                .Where(audit => audit.EntityName == nameof(ChatMessage)
                    && audit.EntityKey == EF.Property<Guid>(message, VersionedColumns.Key).ToString().ToLower() + ":1"
                    && audit.Action == new AuditLogEntry.Created())
                .Select(audit => audit.Timestamp)
                .Min()
        });

    public async Task<Option<IChatStore.Page>> List(Option<Guid> before, int size, CancellationToken cancellationToken)
    {
        var rows = Rows;
        var cursor = before.Match<Guid?>(() => null, value => value);

        if (cursor is { } cursorId)
        {
            var anchor = await Creation(cursorId, cancellationToken);

            if (anchor.IsNone())
            {
                return None;
            }

            var creationTime = anchor.Match(() => throw new InvalidOperationException(), value => value);
            rows = rows.Where(row => row.CreatedAt < creationTime
                || row.CreatedAt == creationTime && row.Id.CompareTo(cursorId) < 0);
        }

        var found = await rows.OrderByDescending(row => row.CreatedAt).ThenByDescending(row => row.Id)
            .Take(size + 1).AsNoTracking().ToListAsync(cancellationToken);
        var page = found.Take(size).ToArray();

        return Some(new IChatStore.Page(
            await Messages(page.Reverse().ToArray(), cancellationToken),
            found.Count > size ? Some(page[^1].Id) : None));
    }

    public async Task<IReadOnlyList<IChatStore.Message>> Find(
        IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        await Messages(await Rows.Where(row => ids.Contains(row.Id)).AsNoTracking().ToListAsync(cancellationToken),
            cancellationToken);

    public async Task<IChatStore.SaveResult> Add(
        Guid authorId, string text, Option<Guid> replyToId, CancellationToken cancellationToken, bool isAnonymous = false)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var replyTo = replyToId.Match<Guid?>(() => null, value => value);

        if (replyTo is { } parent && !await Latest.OfKey(parent).AnyAsync(cancellationToken))
        {
            return new(IChatStore.SaveStatus.InvalidReply);
        }

        var id = Guid.CreateVersion7();
        var result = await Save(new ChatMessage(text, isAnonymous), id, 1, authorId, replyTo, cancellationToken);

        if (result.Status == IChatStore.SaveStatus.Saved)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    public async Task<IChatStore.SaveResult> Update(
        Guid id, long version, Guid authorId, string text, CancellationToken cancellationToken, Option<bool> isAnonymous = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var found = await Latest.OfKey(id)
            .Select(message => new
            {
                Version = EF.Property<long>(message, VersionedColumns.Version),
                AuthorId = EF.Property<Guid>(message, ChatMessageConfiguration.AuthorIdProperty),
                ReplyToId = EF.Property<Guid?>(message, ChatMessageConfiguration.ReplyToIdProperty),
                message.IsAnonymous
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (found is null)
        {
            return new(IChatStore.SaveStatus.NotFound);
        }

        if (found.AuthorId != authorId)
        {
            return new(IChatStore.SaveStatus.Forbidden);
        }

        var created = await Creation(id, cancellationToken);

        if (created.IsNone())
        {
            return new(IChatStore.SaveStatus.Expired);
        }
        var creationTime = created.Match(() => throw new InvalidOperationException(), value => value);
        if (timeProvider.GetUtcNow() >= creationTime + ChatMessage.EditWindow)
        {
            return new(IChatStore.SaveStatus.Expired);
        }

        if (found.Version != version)
        {
            return new(IChatStore.SaveStatus.Conflict);
        }

        var result = await Save(new ChatMessage(text, isAnonymous.Match(() => found.IsAnonymous, value => value)),
            id, version + 1, authorId, found.ReplyToId, cancellationToken);

        if (result.Status == IChatStore.SaveStatus.Saved)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return result;
    }

    public async Task<bool> Delete(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var deleted = await context.MarkSoftDeletedAsync(context.ChatMessages.OfKey(id), cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return deleted > 0;
    }

    private async Task<IChatStore.SaveResult> Save(
        ChatMessage message,
        Guid id,
        long version,
        Guid authorId,
        Guid? replyToId,
        CancellationToken cancellationToken)
    {
        await context.ChatMessages.AddAsync(message, cancellationToken);
        var entry = context.Entry(message);
        entry.StampVersionedKey(id, version);
        entry.Property<Guid>(ChatMessageConfiguration.AuthorIdProperty).CurrentValue = authorId;
        entry.Property<Guid?>(ChatMessageConfiguration.ReplyToIdProperty).CurrentValue = replyToId;
        if (version == 1 && !context.SelectedContentLocale.IsNone())
        {
            await context.StageContentLocale(nameof(ChatMessage), id, context.SelectedContentLocale, cancellationToken);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return new(IChatStore.SaveStatus.Saved, id);
        }
        catch (DbUpdateException exception)
        {
            logger.LogWarning(exception, "Chat message {MessageId} version {Version} could not be saved.", id, version);
            context.ChangeTracker.Clear();
            return new(IChatStore.SaveStatus.Conflict);
        }
    }

    private async Task<Option<DateTimeOffset>> Creation(Guid id, CancellationToken cancellationToken)
    {
        var key = $"{id.ToString().ToLowerInvariant()}:1";
        return (await context.AuditLogEntries
            .Where(audit => audit.EntityName == nameof(ChatMessage) && audit.EntityKey == key
                && audit.Action == new AuditLogEntry.Created())
            .Select(audit => (DateTimeOffset?)audit.Timestamp).MinAsync(cancellationToken)).ToOption();
    }

    private async Task<IReadOnlyList<IChatStore.Message>> Messages(
        IReadOnlyCollection<Row> rows, CancellationToken cancellationToken)
    {
        var times = await context.AuditTimesAsync<ChatMessage>(
            rows.ToDictionary(row => row.Id, row => row.Version), cancellationToken);
        return rows.Select(row => new IChatStore.Message(row.Id, row.Version, row.AuthorId, row.Text, row.ReplyToId.ToOption(),
            row.CreatedAt, times[row.Id].UpdatedAt, row.IsAnonymous)).ToArray();
    }

    private sealed record Row
    {
        public Guid Id { get; init; }
        public long Version { get; init; }
        public Guid AuthorId { get; init; }
        public required string Text { get; init; }
        public Guid? ReplyToId { get; init; }
        public bool IsAnonymous { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
    }
}
