using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.ContentLinks;
using Behind.Common.WebApi.Middleware;
using Behind.Forum.Common;
using Behind.Forum.Database;
using Behind.Forum.Database.Commands;
using Behind.Forum.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Forum.WebApi.Endpoints;

public sealed record BoardRequest(
    [property: Required, MaxLength(200)] string Name,
    [property: MaxLength(2000)] string? Description,
    ModerationMode? Moderation,
    Guid? CategoryId = null);

public sealed record BoardCategoryRequest([property: Required, MaxLength(200)] string Name);

public sealed record PostRequest(
    Guid BoardId,
    Guid? TopicId,
    [property: MaxLength(200)] string? Title,
    [property: Required, MaxLength(20000)] string Body,
    bool? IsAnonymous = null);

public sealed record ReviewRequest(PublicationState State);

public sealed record UserRuleRequest(Guid UserId, ModerationMode Moderation);

public sealed record SaveTopicLinksRequest(ContentLinkTarget[]? Targets);

public sealed record PostResponse(
    Guid Id, long Version, Guid BoardId, Guid? TopicId, Guid? AuthorId,
    string Author, string? PictureUrl, string Title, string Body, PublicationState State,
    bool IsAnonymous = false, bool CanEdit = false, bool CanDelete = false)
{
    public IReadOnlyList<ContentLinkTargetInfo> Links { get; init; } = [];
}

public sealed record PostPage(long Total, int Index, long PageCount, IReadOnlyList<PostResponse> Items);

public sealed record BoardDetails(
    string Name, string Description, ModerationMode? Moderation, Guid? CategoryId);

public sealed record BoardResponse(Guid Key, long Version, BoardDetails Entity);

public sealed record BoardPage(long Total, int Index, long PageCount, IReadOnlyList<BoardResponse> Items);

public sealed record BoardCategoryDetails(string Name);

public sealed record BoardCategoryResponse(Guid Key, long Version, BoardCategoryDetails Entity);

public sealed record BoardCategoryPage(long Total, int Index, long PageCount, IReadOnlyList<BoardCategoryResponse> Items);

public sealed record PostSavedResponse(Guid Id, long Version, PublicationState State);

public static class ForumEndpoints
{
    [IgnoreETag]
    public static async Task<IResult> Boards(
        HttpContext http, ForumQueries queries, IAuthorizationService authorization,
        [FromQuery] int? page, [FromQuery] bool deleted = false) =>
        await http.WithDeletionState(authorization, deleted, async state =>
        {
            var boards = await queries.Boards(Paging(page.ToOption()), state, http.RequestAborted);

            return Results.Ok(new BoardPage(boards.Total, boards.Index, boards.PageCount,
                boards.Items.Select(board => new BoardResponse(board.Key, board.Version,
                    new BoardDetails(
                        board.Entity.Board.Name, board.Entity.Board.Description, board.Entity.Board.Moderation, board.Entity.CategoryId)))
                    .ToArray()));
        });

    [IgnoreETag]
    public static async Task<IResult> Categories(ForumQueries queries, CancellationToken cancellationToken) =>
        Results.Ok((await queries.ActiveCategories(cancellationToken))
            .Select(category => new BoardCategoryResponse(
                category.Key, category.Version, new BoardCategoryDetails(category.Entity.Name)))
            .ToArray());

    [IgnoreETag]
    public static async Task<IResult> ManageCategories(
        HttpContext http, ForumQueries queries, IAuthorizationService authorization,
        [FromQuery] int? page, [FromQuery] bool deleted = false) =>
        await http.WithDeletionState(authorization, deleted, async state =>
        {
            var categories = await queries.Categories(Paging(page.ToOption()), state, http.RequestAborted);

            return Results.Ok(new BoardCategoryPage(
                categories.Total, categories.Index, categories.PageCount,
                categories.Items.Select(category => new BoardCategoryResponse(
                    category.Key, category.Version, new BoardCategoryDetails(category.Entity.Name)))
                    .ToArray()));
        });

    [IgnoreETag]
    public static async Task<IResult> Posts(
        HttpContext http, ForumQueries queries, IModuleUsers users,
        [FromQuery] Guid? boardId, [FromQuery] Guid? topicId, [FromQuery] int? page,
        IAuthorizationService? authorization = null, IModuleIdentity? identity = null,
        IContentLinks? links = null)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;

        return Results.Ok(await ToPage(
            await queries.Posts(Paging(page.ToOption()), boardId.ToOption(), topicId.ToOption(), false, None,
                DeletionState.Active, http.RequestAborted),
            users, http.RequestAborted, await CanModerate(http, authorization),
            identity is null ? null : (await identity.UserId(http)).ToNullable(),
            links));
    }

    [IgnoreETag]
    public static async Task<IResult> LatestWidgetPosts(
        HttpContext http, ForumQueries queries, IModuleUsers users, IModuleCreationOrder ordering,
        [FromQuery] int? limit, IAuthorizationService? authorization = null, IModuleIdentity? identity = null,
        IContentLinks? links = null)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var page = await queries.LatestPosts(ordering, Math.Clamp(limit ?? 5, 1, 50), http.RequestAborted);

        return Results.Ok(await ToPage(page, users, http.RequestAborted, await CanModerate(http, authorization),
            identity is null ? null : (await identity.UserId(http)).ToNullable(),
            links));
    }

    [IgnoreETag]
    public static async Task<IResult> ManagePosts(
        HttpContext http, ForumQueries queries, IModuleUsers users, IAuthorizationService authorization,
        [FromQuery] int? page, [FromQuery] PublicationState? state, [FromQuery] bool deleted = false,
        IContentLinks? links = null) =>
        await http.WithDeletionState(authorization, deleted, async deletion =>
            Results.Ok(await ToPage(
                await queries.Posts(Paging(page.ToOption()), None, None, true, state.ToOption(), deletion, http.RequestAborted),
                users, http.RequestAborted, await CanModerate(http, authorization), links: links)));

    [IgnoreETag]
    public static async Task<IResult> CreatePost(
        PostRequest request, HttpContext http, IModuleIdentity identity,
        ForumQueries queries, ForumPostCommands commands, IOptionsMonitor<ForumSettings> settings)
    {
        var identityResult = await identity.UserId(http);
        if (identityResult.IsNone())
        {
            return Results.Unauthorized();
        }
        var userId = identityResult.Match(() => throw new InvalidOperationException(), value => value);

        var board = await queries.Board(request.BoardId, http.RequestAborted);

        if (board.IsNone())
        {
            return Results.NotFound();
        }
        var currentBoard = board.Match(() => throw new InvalidOperationException(), value => value);

        var state = settings.CurrentValue.InitialState(
            currentBoard.Entity.Board.Moderation.ToOption(), await queries.UserMode(userId, http.RequestAborted));
        var result = await commands.Create(
            request.BoardId,
            request.TopicId,
            userId,
            new ForumPost(request.TopicId.HasValue ? "" : request.Title ?? "", request.Body, state, request.IsAnonymous ?? false),
            http.RequestAborted);

        return result is VersionedSaveResult.Saved saved
            ? Results.Created($"/forum/posts/{saved.Id.Key}", new PostSavedResponse(saved.Id.Key, saved.Id.Version, state))
            : result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> GetPost(Guid id, HttpContext http, ForumQueries queries, IModuleUsers users,
        IAuthorizationService? authorization = null, IModuleIdentity? identity = null,
        IContentLinks? links = null)
    {
        http.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var post = await queries.Post(id, http.RequestAborted);

        if (post.IsNone())
        {
            return Results.NotFound();
        }
        var currentPost = post.Match(() => throw new InvalidOperationException(), value => value);
        if (currentPost.Entity.Post.State != PublicationState.Published
            || (await queries.Board(currentPost.Entity.BoardId, http.RequestAborted)).IsNone())
        {
            return Results.NotFound();
        }

        if (currentPost.Entity.TopicId is { } topicId)
        {
            var topic = await queries.Post(topicId, http.RequestAborted);

            if (topic.IsNone()
                || topic.Match(() => throw new InvalidOperationException(), value => value).Entity.Post.State != PublicationState.Published)
            {
                return Results.NotFound();
            }
        }

        var page = await ToPage(new ForumQueryPage<ForumPostRow>(1, 1, 1, [currentPost]), users, http.RequestAborted,
            await CanModerate(http, authorization), identity is null ? null : (await identity.UserId(http)).ToNullable(),
            links);

        return Results.Ok(page.Items[0]);
    }

    [IgnoreETag]
    public static async Task<IResult> SaveTopicLinks(
        Guid id,
        SaveTopicLinksRequest request,
        HttpContext http,
        ForumQueries queries,
        IContentLinks links)
    {
        if (request.Targets is null || request.Targets.Length > ContentLinkLimits.MaxLinksPerOwner)
        {
            return Results.BadRequest();
        }

        var post = await queries.Post(id, http.RequestAborted);
        if (post.IsNone())
        {
            return Results.NotFound();
        }

        var topic = post.Match(() => throw new InvalidOperationException(), value => value);
        if (topic.Entity.TopicId is not null
            || topic.Entity.Post.State != PublicationState.Published
            || (await queries.Board(topic.Entity.BoardId, http.RequestAborted)).IsNone())
        {
            return Results.NotFound();
        }

        var saved = await links.Replace(
            new ContentLinkOwner(ForumNames.Key, "topic", id),
            request.Targets,
            http.RequestAborted);
        return saved ? Results.NoContent() : Results.Conflict();
    }

    [IgnoreETag]
    public static async Task<IResult> UpdatePost(
        Guid id, PostRequest request, HttpContext http, ForumQueries queries,
        ForumPostCommands commands, IModuleIdentity identity, IAuthorizationService authorization)
    {
        var identityResult = await identity.UserId(http);
        if (identityResult.IsNone())
        {
            return Results.Unauthorized();
        }
        var viewer = identityResult.Match(() => throw new InvalidOperationException(), value => value);

        var post = await queries.Post(id, http.RequestAborted);

        if (post.IsNone())
        {
            return Results.NotFound();
        }
        var currentPost = post.Match(() => throw new InvalidOperationException(), value => value);

        if (currentPost.Entity.AuthorId != viewer && !await CanModerate(http, authorization))
        {
            return Results.Forbid();
        }

        return (await commands.UpdatePost(id, currentPost.Version, currentPost.Entity.Post with
        {
            Title = currentPost.Entity.TopicId.HasValue ? "" : request.Title ?? "",
            Body = request.Body,
            IsAnonymous = request.IsAnonymous ?? currentPost.Entity.Post.IsAnonymous
        }, http.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> DeletePost(
        Guid id, HttpContext http, ForumQueries queries, ForumPostCommands commands,
        IModuleIdentity identity, IAuthorizationService authorization)
    {
        var identityResult = await identity.UserId(http);
        if (identityResult.IsNone())
        {
            return Results.Unauthorized();
        }
        var viewer = identityResult.Match(() => throw new InvalidOperationException(), value => value);

        var post = await queries.Post(id, http.RequestAborted);

        if (post.IsNone())
        {
            return Results.NotFound();
        }
        var currentPost = post.Match(() => throw new InvalidOperationException(), value => value);

        return currentPost.Entity.AuthorId == viewer || await CanModerate(http, authorization)
            ? (await commands.Delete(id, http.RequestAborted)).ToNoContentResult()
            : Results.Forbid();
    }

    [IgnoreETag]
    public static async Task<IResult> Review(
        Guid id, ReviewRequest request, HttpContext http, ForumQueries queries, ForumPostCommands commands)
    {
        if (!Enum.IsDefined(request.State))
        {
            return Results.BadRequest();
        }

        var post = await queries.Post(id, http.RequestAborted);

        if (post.IsNone())
        {
            return Results.NotFound();
        }
        var currentPost = post.Match(() => throw new InvalidOperationException(), value => value);
        return (await commands.UpdatePost(id, currentPost.Version, currentPost.Entity.Post with { State = request.State }, http.RequestAborted)).ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> SaveBoard(
        BoardRequest request, HttpContext http, ForumBoardCommands commands,
        IOptionsMonitor<ForumSettings> settings, Guid? id = null)
    {
        if (request.Moderation is { } mode && !Enum.IsDefined(mode))
        {
            return Results.BadRequest();
        }

        if (request.Moderation.HasValue && !settings.CurrentValue.AllowBoardOverrides)
        {
            return Results.Conflict(new { Reason = "boardOverridesDisabled" });
        }

        var draft = new ForumBoard(request.Name, request.Description ?? "", request.Moderation);
        var result = await commands.Save(id, draft, request.CategoryId, http.RequestAborted);

        return result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> SaveCategory(
        BoardCategoryRequest request, HttpContext http, IVersionedCommands<ForumBoardCategory> commands, Guid? id = null)
    {
        var category = new ForumBoardCategory(request.Name);
        var result = id.HasValue
            ? await commands.Update(id.Value, category, http.RequestAborted)
            : await commands.Create(category, http.RequestAborted);

        return result.ToResult();
    }

    [IgnoreETag]
    public static async Task<IResult> DeleteCategory(
        Guid id, HttpContext http, ForumQueries queries, IVersionedCommands<ForumBoardCategory> commands)
    {
        if (await queries.CategoryIsAssigned(id, http.RequestAborted))
        {
            return Results.Conflict(new { Reason = "categoryInUse" });
        }

        return (await commands.Delete(id, http.RequestAborted)).ToNoContentResult();
    }

    [IgnoreETag]
    public static async Task<IResult> Rules(
        HttpContext http, ForumQueries queries, IModuleUsers users, IAuthorizationService authorization,
        [FromQuery] int? page, [FromQuery] bool deleted = false) =>
        await http.WithDeletionState(authorization, deleted, async state =>
        {
            var rules = await queries.UserRules(Paging(page.ToOption()), state, http.RequestAborted);
            var profiles = await users.Find(rules.Items.Select(rule => rule.Key).ToArray(), http.RequestAborted);

            return Results.Ok(new { rules.Total, rules.Index, rules.PageCount,
                Items = rules.Items.Select(rule => new
                {
                    Id = rule.Key, rule.Version, UserId = rule.Key, rule.Entity.Moderation,
                    Name = profiles.FirstOrDefault(profile => profile.Id == rule.Key)?.DisplayName ?? ""
                }) });
        });

    [IgnoreETag]
    public static async Task<IResult> SaveRule(
        UserRuleRequest request, HttpContext http, IVersionedCommands<ForumUserModeration> commands,
        IOptionsMonitor<ForumSettings> settings)
    {
        if (!settings.CurrentValue.AllowUserOverrides)
        {
            return Results.Conflict(new { Reason = "userOverridesDisabled" });
        }

        if (!Enum.IsDefined(request.Moderation) || request.UserId == Guid.Empty)
        {
            return Results.BadRequest();
        }

        var draft = new ForumUserModeration(request.Moderation);

        if (await commands.Ensure(request.UserId, draft, http.RequestAborted))
        {
            return Results.Ok();
        }

        return (await commands.Update(request.UserId, draft, http.RequestAborted)).ToResult();
    }

    public static IResult Settings(IOptionsMonitor<ForumSettings> settings) => Results.Ok(settings.CurrentValue);

    private static Flipper Paging(Option<int> page) => Flipper.Create(page, 20, 20, 100);

    private static async Task<bool> CanModerate(HttpContext http, IAuthorizationService? authorization) =>
        authorization is not null && (await authorization.HoldsGrantAsync(http.User, ForumNames.Moderate)
            || await authorization.HoldsGrantAsync(http.User, ForumNames.Manage));

    private static async Task<PostPage> ToPage(
        ForumQueryPage<ForumPostRow> page, IModuleUsers users, CancellationToken cancellationToken,
        bool canModerate = false, Guid? viewer = null, IContentLinks? links = null)
    {
        var profiles = await users.Find(page.Items.Where(post => !post.Entity.Post.IsAnonymous || canModerate)
            .Select(post => post.Entity.AuthorId).Distinct().ToArray(), cancellationToken);
        var topicIds = page.Items
            .Where(post => post.Entity.TopicId is null && post.Entity.Post.State == PublicationState.Published)
            .Select(post => post.Key)
            .Distinct()
            .ToArray();
        var linkMap = links is null
            ? new Dictionary<Guid, IReadOnlyList<ContentLinkTargetInfo>>()
            : await links.Resolve(ForumNames.Key, "topic", topicIds, cancellationToken);

        return new PostPage(page.Total, page.Index, page.PageCount, page.Items.Select(row =>
        {
            var post = row.Entity.Post;
            var hidden = post.IsAnonymous && !canModerate;
            var profile = hidden ? null : profiles.FirstOrDefault(user => user.Id == row.Entity.AuthorId);
            var canEdit = canModerate || viewer == row.Entity.AuthorId;

            return new PostResponse(row.Key, row.Version, row.Entity.BoardId, row.Entity.TopicId, hidden ? null : row.Entity.AuthorId,
                hidden ? "" : profile?.DisplayName ?? row.Entity.AuthorId.ToUserLabel(None),
                profile?.PictureId.Match<string?>(() => null, picture => $"/profile/images/{picture}"),
                post.Title, post.Body, post.State, post.IsAnonymous, canEdit, canEdit)
            {
                Links = linkMap.GetValueOrDefault(row.Key, [])
            };
        }).ToArray());
    }
}
