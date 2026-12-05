using Behind.Common;

namespace Behind.Core.Domain;

public sealed record WebPushSubscription(
    VersionedKey<Guid> Id,
    [property: Sensible] Guid UserId,
    [property: Sensible] Guid SessionId,
    [property: Sensible] string Endpoint,
    [property: Sensible] string P256dh,
    [property: Sensible] string Auth,
    bool Enabled)
{
    private WebPushSubscription() : this(new(Guid.Empty), Guid.Empty, Guid.Empty, "", "", "", false)
    {
    }
}
