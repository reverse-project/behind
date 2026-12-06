using Behind.Common.Database.Modules;
using Microsoft.AspNetCore.Http;

namespace Behind.Common.WebApi;

public interface IModuleNotificationAccess
{
    string ModuleKey { get; }

    Task<bool> CanRead(
        HttpContext http, Guid userId, ModuleNotification notification, CancellationToken cancellationToken);

    Task<bool> CanReadForUser(Guid userId, ModuleNotification notification, CancellationToken cancellationToken) =>
        Task.FromResult(false);
}
