using Behind.Common;
using Behind.Common.Database;
using static Behind.Common.FunctionalExtensions;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.Database;

public partial class AbstractCoreContext : IRepository<AuditLogEntry, Guid>
{
    public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
    
    public Guid GetKey(AuditLogEntry entity) => Entry(entity).Property<Guid>("Id").CurrentValue;

    async Task<Option<AuditLogEntry>> IRepository<AuditLogEntry, Guid>.TryFindAsync(
        Guid key,
        CancellationToken cancellationToken
    )
    {
        var query = from audit in AuditLogEntries
            where EF.Property<Guid>(audit, "Id") == key
            join u in Users
                on EF.Property<Guid?>(audit, "UserId") equals EF.Property<Guid?>(u, "Id") into userGroup
            from dbUser in userGroup.DefaultIfEmpty()
            join b in Users
                on EF.Property<Guid?>(audit, "BehalfOfId") equals EF.Property<Guid?>(b, "Id") into
                behalfOfGroup
            from dbBehalfOf in behalfOfGroup.DefaultIfEmpty()
            select new
            {
                Audit = audit,
                UserId = EF.Property<Guid?>(audit, "UserId"),
                dbUser.DisplayName,
                BehalfOfId = EF.Property<Guid?>(audit, "BehalfOfId"),
                BehalfOfDisplayName = dbBehalfOf.DisplayName,
                PrimaryEmails = Emails
                    .Where(e => EF.Property<Guid>(e, "UserId") == EF.Property<Guid?>(audit, "UserId"))
                    .Select(e => e.Value)
                    .ToList(),
                BehalfOfEmails = Emails
                    .Where(e => EF.Property<Guid>(e, "UserId") == EF.Property<Guid?>(audit, "BehalfOfId"))
                    .Select(e => e.Value)
                    .ToList()
            };

        var result = await query.AsNoTracking().FirstOrDefaultAsync(cancellationToken);

        if (result is null)
        {
            return None;
        }

        var ids = new[] { result.UserId, result.BehalfOfId }.OfType<Guid>().ToList();
        var services = await this.ServiceUserNames(ids, cancellationToken);
        User user = result.UserId.HasValue
            ? result.UserId.Value.ToUser(result.DisplayName.ToOption(), result.PrimaryEmails, services)
            : new GuestUser(None);

        Option<User> behalfOf = result.BehalfOfId.HasValue
            ? Some(result.BehalfOfId.Value.ToUser(result.BehalfOfDisplayName.ToOption(), result.BehalfOfEmails, services))
            : None;

        return Some(result.Audit with
        {
            User = user,
            BehalfOf = behalfOf,
            ActorId = result.UserId.ToOption(),
            BehalfOfActorId = result.BehalfOfId.ToOption()
        });
    }
    async Task IRepository<AuditLogEntry, Guid>.
        AddAsync(AuditLogEntry aggregate, CancellationToken cancellationToken) =>
        await AuditLogEntries.AddAsync(aggregate, cancellationToken);

    void IRepository<AuditLogEntry, Guid>.Update(AuditLogEntry aggregate) =>
        AuditLogEntries.ToImmutableEntityRepository(this).UpdateImmutable([GetKey(aggregate)], aggregate);

    void IRepository<AuditLogEntry, Guid>.Update(Guid key, AuditLogEntry aggregate) =>
        AuditLogEntries.ToImmutableEntityRepository(this).UpdateImmutable([key], aggregate);
    
    void IRepository<AuditLogEntry, Guid>.Delete(AuditLogEntry aggregate) =>
        AuditLogEntries.ToImmutableEntityRepository(this).RemoveImmutable(aggregate);

    Task IRepository<AuditLogEntry, Guid>.DeleteAsync(Guid key, CancellationToken cancellationToken) =>
        this.DeleteByKeyAsync<AuditLogEntry>([key], cancellationToken);
}