using Behind.Common;

namespace Behind.Common.Database;

public interface IImmutableEntityRepository<TEntity> where TEntity : class
{
    Task<Option<TEntity>> FindImmutableAsync(params object[] keyValues);
    Task AddImmutableAsync(TEntity entity);
    void RemoveImmutable(TEntity entity);
    void UpdateImmutable(TEntity entity);
    void UpdateImmutable(object[] keyValues, TEntity entity);
}