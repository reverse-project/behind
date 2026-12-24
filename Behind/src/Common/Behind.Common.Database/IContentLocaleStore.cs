namespace Behind.Common.Database;

public interface IContentLocaleStore : IContentLocaleContext
{
    Option<string> SelectedContentLocale { get; set; }
    bool ContentLocaleSpecified { get; set; }
    Task<Option<string>> FindContentLocale(string entityType, Guid entityId, CancellationToken cancellationToken);
    Task<Option<Option<string>>> FindEffectiveContentLocale(
        string entityType, Guid entityId, CancellationToken cancellationToken);
    Task StageContentLocale(string entityType, Guid entityId, Option<string> locale, CancellationToken cancellationToken);
    IQueryable<TEntity> InContentLocale<TEntity>(
        IQueryable<TEntity> source, string entityType, Option<string> locale) where TEntity : class;
}
