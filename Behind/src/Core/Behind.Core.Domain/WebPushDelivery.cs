namespace Behind.Core.Domain;

public sealed record WebPushDelivery(
    string Status,
    int Attempts)
{
    private WebPushDelivery() : this("", 0)
    {
    }
}
