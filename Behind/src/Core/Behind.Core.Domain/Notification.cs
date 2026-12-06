using Behind.Common;

namespace Behind.Core.Domain;

public sealed record Notification(
    VersionedKey<Guid> Id,
    string ModuleKey,
    [property: Sensible] string EventKey,
    string TitleKey,
    [property: Sensible] string Link,
    [property: Sensible] Guid? RecipientId,
    string? RequiredGrant)
{
    public const int ModuleKeyMaxLength = 128;
    public const int EventKeyMaxLength = 2048;
    public const int TitleKeyMaxLength = 256;
    public const int LinkMaxLength = 2048;
    public const int RequiredGrantMaxLength = 256;

    private Notification() : this(new(Guid.Empty), "", "", "", "", null, null)
    {
    }
}

public sealed record NotificationReceipt(
    VersionedKey<Guid> Id,
    [property: Sensible] Guid NotificationId,
    [property: Sensible] Guid UserId,
    bool IsRead,
    bool IsArchived)
{
    private NotificationReceipt() : this(new(Guid.Empty), Guid.Empty, Guid.Empty, false, false)
    {
    }
}
