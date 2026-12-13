using Behind.Common;

namespace Behind.Core.Database;

public interface IChatStore
{
    sealed record Message(
        Guid Id, long Version, Guid AuthorId, string Text, Option<Guid> ReplyToId,
        DateTimeOffset CreatedAt, Option<DateTimeOffset> UpdatedAt, bool IsAnonymous = false);

    sealed record Page(IReadOnlyList<Message> Items, Option<Guid> NextCursor);

    enum SaveStatus { Saved, NotFound, Forbidden, Expired, Conflict, InvalidReply }

    sealed record SaveResult(SaveStatus Status, Option<Guid> Id = default);

    Task<Option<Page>> List(Option<Guid> before, int size, CancellationToken cancellationToken);
    Task<IReadOnlyList<Message>> Find(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);
    Task<SaveResult> Add(Guid authorId, string text, Option<Guid> replyToId, CancellationToken cancellationToken, bool isAnonymous = false);
    Task<SaveResult> Update(Guid id, long version, Guid authorId, string text, CancellationToken cancellationToken, Option<bool> isAnonymous = default);
    Task<bool> Delete(Guid id, CancellationToken cancellationToken);
}
