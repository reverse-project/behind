using Behind.Common;

namespace Behind.FanSub.Database.Queries;

public sealed record FanSubFavouriteListing(
    string Kind,
    Guid Id,
    string Name,
    Guid IntellectualPropertyId,
    string IntellectualPropertyName,
    string? WorkName,
    Option<Guid> ReleaseId);

public interface IFanSubFavourites
{
    Task<bool> IsVisible(string kind, Guid targetId, CancellationToken cancellationToken = default);
    Task<bool> Has(Guid userId, string kind, Guid targetId, CancellationToken cancellationToken = default);
    Task Add(Guid userId, string kind, Guid targetId, CancellationToken cancellationToken = default);
    Task Remove(Guid userId, string kind, Guid targetId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<FanSubFavouriteListing>> ListForUser(Guid userId, CancellationToken cancellationToken = default);
    Task<long> CountForProperty(Guid propertyId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Guid>> ListPropertyUsers(Guid propertyId, int offset, int limit, CancellationToken cancellationToken = default);
}
