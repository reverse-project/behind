using Behind.Common;

namespace Behind.Core.Domain;

public sealed record WebPushSubscription(
    [property: Sensible] string Endpoint,
    [property: Sensible] string P256dh,
    [property: Sensible] string Auth,
    bool Enabled)
{
    private WebPushSubscription() : this("", "", "", false)
    {
    }
}
