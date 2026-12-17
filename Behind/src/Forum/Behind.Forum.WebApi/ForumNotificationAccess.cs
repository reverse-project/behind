using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Forum.Common;
using Behind.Forum.Database;
using Microsoft.AspNetCore.Http;

namespace Behind.Forum.WebApi;

public sealed class ForumNotificationAccess(ForumQueries queries) : IModuleNotificationAccess
{
    public string ModuleKey => ForumNames.Key;

    public Task<bool> CanRead(
        HttpContext http, Guid userId, ModuleNotification notification, CancellationToken cancellationToken) =>
        CanReadForUser(userId, notification, cancellationToken);

    public async Task<bool> CanReadForUser(
        Guid userId, ModuleNotification notification, CancellationToken cancellationToken)
    {
        var parts = notification.EventKey.Split(':');
        if (parts.Length != 3 || parts[0] is not ("forum-moderation" or "forum-review")
            || !Guid.TryParse(parts[1], out var id))
        {
            return false;
        }

        var post = await queries.Post(id, cancellationToken);
        if (post.IsNone())
        {
            return false;
        }
        var current = post.Match(() => throw new InvalidOperationException(), value => value);
        if ((await queries.Board(current.Entity.BoardId, cancellationToken)).IsNone())
        {
            return false;
        }
        if (current.Entity.TopicId is { } topic && (await queries.Post(topic, cancellationToken)).IsNone())
        {
            return false;
        }

        return parts[0] != "forum-review" || current.Entity.AuthorId == userId;
    }
}
