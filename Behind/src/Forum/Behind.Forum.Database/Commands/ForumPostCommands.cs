using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Forum.Common;
using Behind.Forum.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Forum.Database.Commands;

public sealed class ForumPostCommands(IForumContext context, IModuleNotifications notifications) : VersionedCommands<ForumPost, ForumPost>(context)
{
    private Guid _boardId;
    private Guid? _topicId;
    private Guid _authorId;
    private ForumBoard? _board;
    private Option<ForumPost> _topic;

    public async Task<VersionedSaveResult> Create(
        Guid boardId,
        Guid? topicId,
        Guid authorId,
        ForumPost draft,
        CancellationToken cancellationToken = default)
    {
        _boardId = boardId;
        _topicId = topicId;
        _authorId = authorId;
        return await base.Create(draft, cancellationToken);
    }

    public async Task<VersionedSaveResult> UpdatePost(
        Guid key,
        long expectedVersion,
        ForumPost draft,
        CancellationToken cancellationToken = default)
    {
        var relation = await context.ForumPosts.LatestOf(context.ForumPosts).OfKey(key)
            .Select(post => new
            {
                BoardId = EF.Property<Guid>(post, "BoardId"),
                TopicId = EF.Property<Guid?>(post, "TopicId"),
                AuthorId = EF.Property<Guid>(post, "AuthorId")
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (relation is null)
        {
            return new VersionedSaveResult.NotFound();
        }
        _boardId = relation.BoardId;
        _topicId = relation.TopicId;
        _authorId = relation.AuthorId;
        return await base.Update(key, expectedVersion, draft, cancellationToken);
    }

    protected override ForumPost Build(ForumPost draft)
    {
        var entity = draft with { Title = draft.Title.Trim(), Body = draft.Body.Trim(), Board = _board!, Topic = _topic };
        Database.Entry(entity).Property<Guid>("BoardId").CurrentValue = _boardId;
        Database.Entry(entity).Property<Guid?>("TopicId").CurrentValue = _topicId;
        Database.Entry(entity).Property<Guid>("AuthorId").CurrentValue = _authorId;
        return entity;
    }

    protected override async Task Saved(VersionedKey<Guid> id, ForumPost draft, CancellationToken cancellationToken)
    {
        if (draft.State == PublicationState.Pending)
        {
            await notifications.Raise(new ModuleNotification(
                ForumNames.Key, $"forum-moderation:{id.Key}:{id.Version}", "notifications.forumModeration",
                "#/manage/forum", None, Some(ForumNames.Moderate)), cancellationToken);
        }
        else if (id.Version > 1)
        {
            var previous = await context.ForumPosts.OfKey(id.Key)
                .Where(post => EF.Property<long>(post, VersionedColumns.Version) == id.Version - 1)
                .Select(post => post.State).SingleAsync(cancellationToken);
            if (previous == PublicationState.Pending)
            {
                await notifications.Raise(new ModuleNotification(
                    ForumNames.Key, $"forum-review:{id.Key}:{id.Version}", "notifications.forumReview",
                    "#/forum", Some(_authorId), Some(ForumNames.Read)), cancellationToken);
            }
        }
    }

    protected override async Task<Option<string>> Validate(Guid key, ForumPost draft, CancellationToken cancellationToken)
    {
        _board = await context.ForumBoards.LatestOf(context.ForumBoards).OfKey(_boardId).FirstOrDefaultAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(draft.Body) || draft.Body.Length > 20000 || draft.Title.Length > 200
            || _topicId is null && string.IsNullOrWhiteSpace(draft.Title) || !Enum.IsDefined(draft.State))
        {
            return Some("invalid");
        }

        if (_board is null)
        {
            return Some("unknownBoard");
        }

        _topic = None;
        if (_topicId is { } topic)
        {
            var topicPost = await context.ForumPosts.LatestOf(context.ForumPosts).OfKey(topic)
                .FirstOrDefaultAsync(post => EF.Property<Guid?>(post, "TopicId") == null
                    && EF.Property<Guid>(post, "BoardId") == _boardId
                    && post.State == PublicationState.Published, cancellationToken);
            if (topicPost is null)
            {
                return Some("unknownTopic");
            }
            _topic = topicPost;
        }

        return None;
    }

    protected override async Task<bool> IsReferenced(Guid key, CancellationToken cancellationToken)
    {
        using var scope = context.SoftDelete.IncludeDeleted();

        return await context.ForumPosts.AnyAsync(post => EF.Property<Guid?>(post, "TopicId") == key, cancellationToken);
    }
}
