using Behind.Common;
using Behind.Core.Domain;

namespace Behind.Core.Database.Aggregates;

public static class AuditLogEntryExtensions
{
    extension(AuditLogEntry auditLogEntry)
    {
        public AuditLogEntry WithUser(User user) =>
            auditLogEntry with { User = user };

        public AuditLogEntry WithBehalfOf(User behalfOf) =>
            auditLogEntry with { BehalfOf = behalfOf };
    }
}
