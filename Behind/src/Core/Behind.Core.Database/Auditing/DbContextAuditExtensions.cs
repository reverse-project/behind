using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.Database.Auditing;

public static class DbContextAuditExtensions
{
    extension(DbContext context)
    {
        public async Task AddAuditEntriesAsync(
            AuditActor actor,
            DateTimeOffset timestamp,
            CancellationToken cancellationToken = default
        )
        {
            var entries = context.ChangeTracker.Entries()
                .Where(entry => entry.Entity is not AuditLogEntry and not ServiceUserVersion and not EntityLifecycleState)
                .Where(entry =>
                    entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted
                    || (entry.State == EntityState.Unchanged && entry.IsRestored))
                .ToList();

            foreach (var entry in entries)
            {
                var action = await entry.ToAuditActionAsync(cancellationToken);
                var value = action.Match(
                    () => (AuditLogEntry.AuditAction?)null,
                    auditAction => auditAction);
                if (value is null)
                {
                    continue;
                }

                context.AddAuditEntry(
                    new AuditLogEntry(entry.AuditEntityName, entry.AuditEntityKey, value, timestamp),
                    value is AuditLogEntry.ImpersonationStarted
                        ? actor.OnBehalfOf(entry.SessionUserId)
                        : actor);

                if ((value is AuditLogEntry.Deleted or AuditLogEntry.Restored or AuditLogEntry.HardDeleted)
                    && context.Model.FindEntityType(typeof(EntityLifecycleState)) is not null)
                {
                    await context.AdvanceLifecycleTokenAsync(
                        entry.AuditEntityName, entry.AuditEntityKey, cancellationToken);
                }
            }
        }

        public async Task AdvanceLifecycleTokenAsync(
            string entityName,
            string entityKey,
            CancellationToken cancellationToken)
        {
            var state = await context.Set<EntityLifecycleState>().SingleOrDefaultAsync(
                item => item.EntityName == entityName && item.EntityKey == entityKey,
                cancellationToken);
            if (state is null)
            {
                await context.Set<EntityLifecycleState>()
                    .AddAsync(new EntityLifecycleState(entityName, entityKey, 1), cancellationToken);
            }
            else
            {
                state.Advance();
            }
        }

        public void AddAuditEntry(AuditLogEntry auditLogEntry, AuditActor actor)
        {
            var audit = context.Add(auditLogEntry);
            audit.Property<Guid?>("UserId").CurrentValue = actor.UserId.Match(() => (Guid?)null, id => id);
            audit.Property<Guid?>("BehalfOfId").CurrentValue = actor.BehalfOfId.Match(() => (Guid?)null, id => id);
        }
    }
}
