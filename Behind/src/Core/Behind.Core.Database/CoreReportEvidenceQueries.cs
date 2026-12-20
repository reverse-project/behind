using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.Database;

public sealed class CoreReportEvidenceQueries(AbstractCoreContext context)
{
    public sealed record Evidence(Guid AuthorId, string Content);

    public async Task<Option<Evidence>> Find(
        string sourceType, Guid id, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (sourceType == "profile")
        {
            var human = await context.Users.Where(user => EF.Property<Guid>(user, "Id") == id)
                .Select(user => new Evidence(id, user.DisplayName))
                .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
            if (human is not null)
            {
                return Some(human);
            }

            var service = await context.ServiceUsers.Where(user => EF.Property<Guid>(user, "Id") == id)
                .Select(user => new Evidence(id, user.Name))
                .AsNoTracking().SingleOrDefaultAsync(cancellationToken);
            return service.ToOption();
        }

        if (sourceType == "chatMessage")
        {
            return (await context.ChatMessages.LatestOf(context.ChatMessages).OfKey(id)
                .Select(message => new Evidence(
                    EF.Property<Guid>(message, ChatMessageConfiguration.AuthorIdProperty),
                    message.Text))
                .AsNoTracking().SingleOrDefaultAsync(cancellationToken)).ToOption();
        }

        if (sourceType == "newsComment")
        {
            var news = context.LiveNews().ActiveAt(now);
            return (await context.ActiveComments().LatestOf(context.NewsComments).OfKey(id)
                .Where(comment => news.Any(item =>
                    EF.Property<Guid>(item, VersionedColumns.Key)
                    == EF.Property<Guid>(comment, NewsCommentConfiguration.NewsIdProperty)))
                .Select(comment => new Evidence(
                    EF.Property<Guid>(comment, NewsCommentConfiguration.AuthorIdProperty), comment.Content))
                .AsNoTracking().SingleOrDefaultAsync(cancellationToken)).ToOption();
        }

        return None;
    }
}
