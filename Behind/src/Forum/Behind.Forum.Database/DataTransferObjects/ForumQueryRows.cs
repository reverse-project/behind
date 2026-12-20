using Behind.Common.Database;
using Behind.Forum.Domain;

namespace Behind.Forum.Database;

public sealed record ForumBoardRow(ForumBoard Board, Guid? CategoryId);

public sealed record ForumPostRow(ForumPost Post, Guid BoardId, Guid? TopicId, Guid AuthorId);

public sealed record ForumQueryPage<T>(long Total, int Index, long PageCount, IReadOnlyList<Keyed<T>> Items);
