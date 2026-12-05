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
        if (post is null || await queries.Board(post.Entity.BoardId, cancellationToken) is null)
        {
            return false;
        }
        if (post.Entity.TopicId is { } topic && await queries.Post(topic, cancellationToken) is null)
        {
            return false;
        }

        return parts[0] != "forum-review" || post.Entity.AuthorId == userId;
    }
}
