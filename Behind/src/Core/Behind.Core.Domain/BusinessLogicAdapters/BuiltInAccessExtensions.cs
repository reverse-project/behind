using Behind.Core.Domain;

namespace Behind.Core.Domain.BusinessLogicAdapters;

public static partial class BuiltInAccess
{
    extension(BuiltInGrant grant)
    {
        private bool IsDeveloperOnly => grant.Area == GrantArea.Configuration;

        private bool IsAdministrationOnly => grant.Area is GrantArea.AuditLog or GrantArea.Impersonation or GrantArea.Site or GrantArea.News or GrantArea.Article or GrantArea.Menu or GrantArea.Gallery or GrantArea.Download or GrantArea.RouteAlias or GrantArea.Access or GrantArea.Message or GrantArea.PrivateMessageModeration or GrantArea.Schedule;
    }
}
