using Behind.Common;

namespace Behind.Common.Database.Modules;

public sealed record ModuleNotification(
    string ModuleKey,
    string EventKey,
    string TitleKey,
    string Link,
    Option<Guid> RecipientId,
    Option<string> RequiredGrant);

public interface IModuleNotifications
{
    Task<Guid> Raise(ModuleNotification notification, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Guid>> RaiseMany(
        IEnumerable<ModuleNotification> notifications,
        CancellationToken cancellationToken = default);
}
