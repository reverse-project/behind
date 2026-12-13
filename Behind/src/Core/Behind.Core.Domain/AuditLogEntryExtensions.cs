using Behind.Common;

namespace Behind.Core.Domain;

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
