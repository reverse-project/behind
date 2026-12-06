using Behind.Common;

namespace Behind.Core.Domain;

public sealed record WebPushDelivery(
    VersionedKey<Guid> Id,
    [property: Sensible] Guid NotificationId,
    [property: Sensible] Guid SubscriptionId,
    string Status,
    int Attempts)
{
    private WebPushDelivery() : this(new(Guid.Empty), Guid.Empty, Guid.Empty, "", 0)
    {
    }
}
