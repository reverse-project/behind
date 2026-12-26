using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Domain;

namespace Behind.Core.Database.DataTransferObjects;

public sealed record WebPushSubscriptionDto(
    VersionedKey<Guid> Id,
    Guid UserId,
    Guid SessionId,
    string Endpoint,
    string P256dh,
    string Auth,
    bool Enabled)
{
    public WebPushSubscription ToDomain() => new(Endpoint, P256dh, Auth, Enabled);
}

public sealed record WebPushDeliveryDto(
    VersionedKey<Guid> Id,
    Guid NotificationId,
    Guid SubscriptionId,
    string Status,
    int Attempts);
