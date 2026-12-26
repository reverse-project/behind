namespace Behind.FanSub.Domain;

public enum ReleaseDeliveryKind
{
    File,
    WebLink,
    MagnetLink
}

public sealed record ReleaseDeliveryItem(
    ReleaseDeliveryKind Kind,
    string Name,
    Guid? FileId,
    string? Address)
{
    public const string EntityType = nameof(ReleaseDeliveryItem);
    public const int MaxNameLength = 200;
    public const int MaxAddressLength = 2048;
}
