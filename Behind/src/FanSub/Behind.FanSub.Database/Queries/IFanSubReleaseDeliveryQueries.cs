using Behind.Common;
using Behind.FanSub.Domain;

namespace Behind.FanSub.Database.Queries;

public sealed record ReleaseDeliveryListing(
    Guid Id, long Version, Guid ReleaseId, long ReleaseVersion,
    ReleaseDeliveryKind Kind, string Name, Guid? FileId, string? Address);

public interface IFanSubReleaseDeliveryQueries
{
    Task<Option<IReadOnlyList<ReleaseDeliveryListing>>> ListDraft(
        Guid releaseId, long releaseVersion, CancellationToken cancellationToken = default);
    Task<Option<IReadOnlyList<ReleaseDeliveryListing>>> ListPublished(
        Guid releaseId, CancellationToken cancellationToken = default);
    Task<Option<IReadOnlyList<ReleaseDeliveryListing>>> ListSubmission(
        Guid submissionId, CancellationToken cancellationToken = default);
}
