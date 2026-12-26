namespace Behind.Common.Database;

public interface IContentRestrictionStore
{
    Task<Option<int>> StageCopyContentRestriction(
        string entityType, Guid sourceId, Guid targetId, CancellationToken cancellationToken = default);
}
