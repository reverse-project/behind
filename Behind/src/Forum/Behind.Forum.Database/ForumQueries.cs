using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Forum.Common;
using Behind.Forum.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Forum.Database;

public sealed class ForumQueries(IForumContext context)
{
    public async Task<IReadOnlyList<Keyed<ForumBoardCategory>>> ActiveCategories(CancellationToken cancellationToken) =>
        await context.ForumBoardCategories.LatestOf(context.ForumBoardCategories)
            .OrderBy(category => category.Name).ToKeyedAsync(cancellationToken);

    public async Task<ForumQueryPage<ForumBoardCategory>> Categories(
        Flipper page, DeletionState state, CancellationToken cancellationToken)
    {
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var rows = context.InDeletionState(context.ForumBoardCategories, state)
            .LatestOf(context.ForumBoardCategories);
        var total = await rows.LongCountAsync(cancellationToken);

        return new ForumQueryPage<ForumBoardCategory>(
            total, page.Index, page.PageCount(total),
            await page.Apply(rows.OrderBy(category => category.Name)).ToKeyedAsync(cancellationToken));
    }

    public async Task<bool> CategoryIsAssigned(Guid categoryId, CancellationToken cancellationToken)
    {
        using var scope = context.SoftDelete.IncludeDeleted();

        return await context.ForumBoards.LatestOf(context.ForumBoards)
            .AnyAsync(board => EF.Property<Guid?>(board, "CategoryId") == categoryId, cancellationToken);
    }

    public async Task<ForumQueryPage<ForumBoardRow>> Boards(Flipper page, DeletionState state, CancellationToken cancellationToken)
    {
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var rows = context.InDeletionState(context.ForumBoards, state).LatestOf(context.ForumBoards);
        var total = await rows.LongCountAsync(cancellationToken);
        var categories = context.ForumBoardCategories.LatestOf(context.ForumBoardCategories);

        return new ForumQueryPage<ForumBoardRow>(
            total, page.Index, page.PageCount(total),
            await BoardRows(page.Apply(rows.OrderBy(board => categories
                    .Where(category => EF.Property<Guid>(category, VersionedColumns.Key) == EF.Property<Guid?>(board, "CategoryId"))
                    .Select(category => category.Name).FirstOrDefault())
                .ThenBy(board => board.Name)), cancellationToken));
    }

    public async Task<Option<Keyed<ForumBoardRow>>> Board(Guid id, CancellationToken cancellationToken) =>
        (await BoardRows(context.ForumBoards.LatestOf(context.ForumBoards).OfKey(id), cancellationToken))
        .SingleOrDefault().ToOption();

    public async Task<Option<Keyed<ForumPostRow>>> Post(Guid id, CancellationToken cancellationToken) =>
        (await PostRows(context.ForumPosts.LatestOf(context.ForumPosts).OfKey(id), cancellationToken))
        .SingleOrDefault().ToOption();

    public async Task<Option<Keyed<ForumPostRow>>> PublicPost(Guid id, CancellationToken cancellationToken)
    {
        var rows = await PostRows(PublicPosts(context.ForumPosts.LatestOf(context.ForumPosts)).OfKey(id), cancellationToken);
        return rows.SingleOrDefault().ToOption();
    }

    public async Task<ForumQueryPage<ForumPostRow>> Posts(
        Flipper page,
        Option<Guid> boardId,
        Option<Guid> topicId,
        bool management,
        Option<PublicationState> publication,
        DeletionState state,
        CancellationToken cancellationToken)
    {
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var rows = context.InDeletionState(context.ForumPosts, state).LatestOf(context.ForumPosts);

        if (!management)
        {
            rows = topicId.Match(
                    () => PublicPosts(rows).Where(post => EF.Property<Guid?>(post, "TopicId") == null),
                    id => PublicPosts(rows).Where(post => EF.Property<Guid?>(post, "TopicId") == id));
        }
        else
        {
            rows = topicId.Match(
                () => rows,
                id => rows.Where(post => EF.Property<Guid?>(post, "TopicId") == id));
        }

        rows = boardId.Match(() => rows, id => rows.Where(post => EF.Property<Guid>(post, "BoardId") == id));

        if (management)
            rows = publication.Match(() => rows, value => rows.Where(post => post.State == value));

        var total = await rows.LongCountAsync(cancellationToken);

        return new ForumQueryPage<ForumPostRow>(total, page.Index, page.PageCount(total),
            await PostRows(page.Apply(rows.OrderBy(post => EF.Property<Guid>(post, VersionedColumns.Key))), cancellationToken));
    }

    public Task<ForumQueryPage<ForumPostRow>> Posts(
        Flipper page,
        Guid? boardId,
        Guid? topicId,
        bool management,
        PublicationState? publication,
        DeletionState state,
        CancellationToken cancellationToken) =>
        Posts(page, boardId.ToOption(), topicId.ToOption(), management, publication.ToOption(), state, cancellationToken);

    public async Task<ForumQueryPage<ForumPostRow>> LatestPosts(
        IModuleCreationOrder ordering, int limit, CancellationToken cancellationToken)
    {
        var rows = PublicPosts(context.ForumPosts.LatestOf(context.ForumPosts));
        var total = await rows.LongCountAsync(cancellationToken);
        var items = await PostRows(ordering.NewestFirst(rows).Take(limit), cancellationToken);

        return new ForumQueryPage<ForumPostRow>(total, 1, 1, items);
    }

    private IQueryable<ForumPost> PublicPosts(IQueryable<ForumPost> rows)
    {
        var boards = context.ForumBoards.LatestOf(context.ForumBoards);
        var topics = context.ForumPosts.LatestOf(context.ForumPosts);

        return rows.Where(post => post.State == PublicationState.Published
            && boards.Any(board => EF.Property<Guid>(board, VersionedColumns.Key) == EF.Property<Guid>(post, "BoardId"))
            && (EF.Property<Guid?>(post, "TopicId") == null || topics.Any(topic =>
                EF.Property<Guid>(topic, VersionedColumns.Key) == EF.Property<Guid?>(post, "TopicId")
                && EF.Property<Guid?>(topic, "TopicId") == null && topic.State == PublicationState.Published)));
    }

    private async Task<IReadOnlyList<Keyed<ForumBoardRow>>> BoardRows(
        IQueryable<ForumBoard> rows,
        CancellationToken cancellationToken,
        Option<DeletionState> categoryState = default)
    {
        var items = await rows.Select(board => new Keyed<ForumBoardRow>(
                EF.Property<Guid>(board, VersionedColumns.Key),
                EF.Property<long>(board, VersionedColumns.Version),
                new ForumBoardRow(board, EF.Property<Guid?>(board, "CategoryId"))))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var categoryIds = items.Select(item => item.Entity.CategoryId).OfType<Guid>().Distinct().ToArray();
        var categoryRows = context.ForumBoardCategories.LatestOf(context.ForumBoardCategories).OfKeys(categoryIds);
        categoryRows = categoryState.Match(
            () => categoryRows,
            state => context.InDeletionState(categoryRows, state));
        var categories = (await categoryRows.ToKeyedAsync(cancellationToken))
            .ToDictionary(item => item.Key, item => item.Entity);

        return items.Select(item => item with
        {
            Entity = item.Entity with
            {
                Board = item.Entity.Board with
                {
                    Category = item.Entity.CategoryId is { } categoryId && categories.TryGetValue(categoryId, out var category)
                        ? category
                        : None
                }
            }
        }).ToList();
    }

    private async Task<IReadOnlyList<Keyed<ForumPostRow>>> PostRows(
        IQueryable<ForumPost> rows,
        CancellationToken cancellationToken)
    {
        var items = await rows.Select(post => new Keyed<ForumPostRow>(
                EF.Property<Guid>(post, VersionedColumns.Key),
                EF.Property<long>(post, VersionedColumns.Version),
                new ForumPostRow(
                    post,
                    EF.Property<Guid>(post, "BoardId"),
                    EF.Property<Guid?>(post, "TopicId"),
                    EF.Property<Guid>(post, "AuthorId"))))
            .AsNoTracking()
            .ToListAsync(cancellationToken);
        var topicIds = items.Select(item => item.Entity.TopicId).OfType<Guid>().Distinct().ToArray();
        var topicRows = await context.ForumPosts.LatestOf(context.ForumPosts).OfKeys(topicIds)
            .Select(topic => new
            {
                Key = EF.Property<Guid>(topic, VersionedColumns.Key),
                BoardId = EF.Property<Guid>(topic, "BoardId"),
                Post = topic
            }).AsNoTracking().ToListAsync(cancellationToken);
        var boardIds = items.Select(item => item.Entity.BoardId)
            .Concat(topicRows.Select(topic => topic.BoardId)).Distinct().ToArray();
        var categoryState = context.SoftDelete.IncludesDeleted ? None : Some(DeletionState.Active);
        IReadOnlyList<Keyed<ForumBoardRow>> boardRows;
        using (context.SoftDelete.IncludeDeleted())
        {
            boardRows = await BoardRows(
                context.ForumBoards.LatestOf(context.ForumBoards).OfKeys(boardIds), cancellationToken, categoryState);
        }

        var boards = boardRows.ToDictionary(item => item.Key, item => item.Entity.Board);
        var topics = topicRows.ToDictionary(item => item.Key, item => item.Post with
        {
            Board = boards[item.BoardId]
        });

        return items.Select(item => item with
        {
            Entity = item.Entity with
            {
                Post = item.Entity.Post with
                {
                    Board = boards[item.Entity.BoardId],
                    Topic = item.Entity.TopicId is { } topicId && topics.TryGetValue(topicId, out var topic)
                        ? topic
                        : None
                }
            }
        }).ToList();
    }

    public async Task<Option<ModerationMode>> UserMode(Guid userId, CancellationToken cancellationToken) =>
        (await context.ForumUserModerations.OfKey(userId).LatestOf(context.ForumUserModerations)
            .Select(rule => (ModerationMode?)rule.Moderation).SingleOrDefaultAsync(cancellationToken)).ToOption();

    public async Task<ForumQueryPage<ForumUserModeration>> UserRules(
        Flipper page, DeletionState state, CancellationToken cancellationToken)
    {
        using var scope = context.SoftDelete.IncludeDeleted(state == DeletionState.Deleted);
        var rows = context.InDeletionState(context.ForumUserModerations, state).LatestOf(context.ForumUserModerations);
        var total = await rows.LongCountAsync(cancellationToken);

        return new ForumQueryPage<ForumUserModeration>(total, page.Index, page.PageCount(total),
            await page.Apply(rows            .OrderBy(rule => EF.Property<Guid>(rule, "UserId"))).ToKeyedAsync(cancellationToken));
    }
}
