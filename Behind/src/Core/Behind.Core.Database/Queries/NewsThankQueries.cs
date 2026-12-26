using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.Database.Queries;

public sealed class NewsThankQueries(AbstractCoreContext context) : INewsThankQueries
{
    public Task<long> Count(
        Guid newsId,
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken = default) =>
        context.NewsThanks
            .Where(thank => thank.NewsId == newsId
                && thank.ReleaseId == releaseId
                && thank.ReleaseVersion == releaseVersion)
            .LongCountAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> ListUsers(
        Guid newsId,
        Guid releaseId,
        long releaseVersion,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var offset = (int)Math.Min(
            int.MaxValue,
            (long)(Math.Max(page, 1) - 1) * Math.Clamp(pageSize, 1, 50));
        return await context.NewsThanks
            .Where(thank => thank.NewsId == newsId
                && thank.ReleaseId == releaseId
                && thank.ReleaseVersion == releaseVersion)
            .OrderBy(thank => thank.UserId)
            .Skip(offset)
            .Take(Math.Clamp(pageSize, 1, 50))
            .Select(thank => thank.UserId)
            .ToListAsync(cancellationToken);
    }

    public Task<bool> HasThanked(
        Guid newsId,
        Guid releaseId,
        long releaseVersion,
        Guid userId,
        CancellationToken cancellationToken = default) =>
        context.NewsThanks.AnyAsync(thank => thank.NewsId == newsId
            && thank.ReleaseId == releaseId
            && thank.ReleaseVersion == releaseVersion
            && thank.UserId == userId, cancellationToken);

    public async Task Add(
        Guid newsId,
        Guid releaseId,
        long releaseVersion,
        Guid userId,
        CancellationToken cancellationToken = default)
    {
        var provider = context.Database.ProviderName;
        FormattableString command = provider switch
        {
            "Microsoft.EntityFrameworkCore.Sqlite" =>
                $"INSERT OR IGNORE INTO \"NewsThanks\" (\"NewsId\", \"ReleaseId\", \"ReleaseVersion\", \"UserId\") VALUES ({newsId}, {releaseId}, {releaseVersion}, {userId})",
            "Npgsql.EntityFrameworkCore.PostgreSQL" =>
                $"INSERT INTO \"NewsThanks\" (\"NewsId\", \"ReleaseId\", \"ReleaseVersion\", \"UserId\") VALUES ({newsId}, {releaseId}, {releaseVersion}, {userId}) ON CONFLICT DO NOTHING",
            _ => throw new NotSupportedException($"Database provider '{provider}' does not support news thanks.")
        };
        await context.Database.ExecuteSqlAsync(command, cancellationToken);
    }
}
