using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Contact.Common;
using Behind.Contact.Database;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace Behind.Contact.WebApi;

public sealed class ContactNotificationAccess(IContactContext context) : IModuleNotificationAccess
{
    public string ModuleKey => ContactModuleNames.Key;

    public Task<bool> CanRead(
        HttpContext http, Guid userId, ModuleNotification notification, CancellationToken cancellationToken) =>
        CanReadForUser(userId, notification, cancellationToken);

    public async Task<bool> CanReadForUser(
        Guid userId, ModuleNotification notification, CancellationToken cancellationToken)
    {
        var parts = notification.EventKey.Split(':');
        return parts.Length == 2 && parts[0] == "contact-request" && Guid.TryParse(parts[1], out var id)
            && await context.ContactRequests.LatestOf(context.ContactRequests).OfKey(id).AnyAsync(cancellationToken);
    }
}
