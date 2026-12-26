using Behind.Common;

namespace Behind.Core.Domain;

public sealed record Notification(
    string ModuleKey,
    [property: Sensible] string EventKey,
    string TitleKey,
    [property: Sensible] string Link,
    string? RequiredGrant)
{
    public const int ModuleKeyMaxLength = 128;
    public const int EventKeyMaxLength = 2048;
    public const int TitleKeyMaxLength = 256;
    public const int LinkMaxLength = 2048;
    public const int RequiredGrantMaxLength = 256;

    private Notification() : this("", "", "", "", null)
    {
    }
}

public sealed record NotificationReceipt(
    bool IsRead,
    bool IsArchived)
{
    private NotificationReceipt() : this(false, false)
    {
    }
}
