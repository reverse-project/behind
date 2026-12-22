namespace Behind.Core.Database;

public interface INewsThankQueries
{
    Task<long> Count(
        Guid newsId,
        Guid releaseId,
        long releaseVersion,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<Guid>> ListUsers(
        Guid newsId,
        Guid releaseId,
        long releaseVersion,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<bool> HasThanked(
        Guid newsId,
        Guid releaseId,
        long releaseVersion,
        Guid userId,
        CancellationToken cancellationToken = default);

    Task Add(
        Guid newsId,
        Guid releaseId,
        long releaseVersion,
        Guid userId,
        CancellationToken cancellationToken = default);
}
