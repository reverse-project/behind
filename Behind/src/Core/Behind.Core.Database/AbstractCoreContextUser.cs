using Behind.Common;
using Behind.Common.Database;
using static Behind.Common.FunctionalExtensions;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using System.Runtime.CompilerServices;

namespace Behind.Core.Database;

public partial class AbstractCoreContext : IRepository<HumanUser, Guid>
{
    private readonly ConditionalWeakTable<HumanUser, UserKey> _resolvedUserKeys = new();

    private sealed record UserKey(Guid Value);

    public DbSet<HumanUser> Users => Set<HumanUser>();

    public Guid GetKey(HumanUser entity)
    {
        var id = Entry(entity).Property<Guid>("Id").CurrentValue;
        return id != Guid.Empty ? id
            : _resolvedUserKeys.TryGetValue(entity, out var key) ? key.Value
            : FindHumanUserKey(entity);
    }

    public async Task<Guid> GetUserKeyAsync(User user, CancellationToken cancellationToken = default)
    {
        if (user is not HumanUser human)
        {
            throw new ArgumentException("Only a human user has a key.", nameof(user));
        }

        var tracked = Entry(human).Property<Guid>("Id").CurrentValue;

        if (tracked != Guid.Empty)
        {
            return tracked;
        }

        if (_resolvedUserKeys.TryGetValue(human, out var key))
        {
            return key.Value;
        }

        var values = human.Emails.Select(email => email.Value.ToLowerInvariant()).ToList();

        return await Emails
                   .Where(email => values.Contains(email.Value.ToLower()))
                   .Select(email => (Guid?)EF.Property<Guid>(email, "UserId"))
                   .FirstOrDefaultAsync(cancellationToken)
               ?? throw new InvalidOperationException("The user does not exist.");
    }

    async Task<Option<HumanUser>> IRepository<HumanUser, Guid>.TryFindAsync(
        Guid key,
        CancellationToken cancellationToken
    )
    {
        var query = from user in Users
                    where EF.Property<Guid>(user, "Id") == key
                    select new
                    {
                        user.DisplayName,
                        PictureId = EF.Property<Guid?>(user, "ProfilePictureId"),
                        user.Birthday,
                        user.HideEmail,
                        Emails = Emails
                            .Where(e => EF.Property<Guid>(e, "UserId") == EF.Property<Guid>(user, "Id"))
                            .Select(e => new { e.Value, e.ConfirmedAt })
                            .ToList()
                    };

        var userResult = await query.AsNoTracking().FirstOrDefaultAsync(cancellationToken);

        if (userResult is null)
        {
            return None;
        }

        var roleIds = await Set<Dictionary<string, object>>("UserRoles")
            .Where(ur => EF.Property<Guid>(ur, "UserId") == key)
            .Select(ur => EF.Property<Guid>(ur, "RoleId"))
            .ToListAsync(cancellationToken);

        Option<IEnumerable<Role>> roles = None;

        if (roleIds.Count > 0)
        {
            var roleData = await Roles
                .Where(r => roleIds.Contains(EF.Property<Guid>(r, "Id")))
                .Select(r => new { Id = EF.Property<Guid>(r, "Id"), Role = r })
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var roleGrantMappings = await Set<Dictionary<string, object>>("RoleGrants")
                .Where(rg => roleIds.Contains(EF.Property<Guid>(rg, "RoleId")))
                .Select(rg => new
                {
                    RoleId = EF.Property<Guid>(rg, "RoleId"),
                    GrantId = EF.Property<Guid>(rg, "GrantId")
                })
                .ToListAsync(cancellationToken);

            var grantIdList = roleGrantMappings.Select(x => x.GrantId).Distinct().ToList();
            var grantData = await Grants
                .Where(g => grantIdList.Contains(EF.Property<Guid>(g, "Id")))
                .Select(g => new { Id = EF.Property<Guid>(g, "Id"), Grant = g })
                .AsNoTracking()
                .ToListAsync(cancellationToken);

            var grantLookup = grantData.ToDictionary(x => x.Id, x => x.Grant);
            var roleGrantMap = roleGrantMappings
                .GroupBy(x => x.RoleId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.GrantId).ToList());

            var populatedRoles = roleData.Select(rd =>
            {
                var roleGrantIds = roleGrantMap.TryGetValue(rd.Id, out var ids) ? ids : [];
                Option<IEnumerable<Grant>> roleGrants = roleGrantIds.Count > 0
                    ? Some((IEnumerable<Grant>)roleGrantIds.Select(gid => grantLookup[gid]).ToList())
                    : None;
                return (Role)(rd.Role with { Grants = roleGrants });
            }).ToList();

            roles = Some((IEnumerable<Role>)populatedRoles);
        }

        var result = new HumanUser
        {
            DisplayName = userResult.DisplayName,
            Emails = userResult.Emails.Select(e => new Email(e.Value, e.ConfirmedAt)).ToList(),
            Roles = roles,
            Birthday = userResult.Birthday,
            HideEmail = userResult.HideEmail
        };
        _resolvedUserKeys.Add(result, new UserKey(key));
        return Some(result);
    }

    async Task IRepository<HumanUser, Guid>.AddAsync(HumanUser aggregate, CancellationToken cancellationToken) =>
        await Users.AddAsync(aggregate, cancellationToken);

    void IRepository<HumanUser, Guid>.Update(HumanUser aggregate) =>
        UpdateUser(GetKey(aggregate), aggregate);

    void IRepository<HumanUser, Guid>.Update(Guid key, HumanUser aggregate) =>
        UpdateUser(key, aggregate);

    private void UpdateUser(Guid key, HumanUser aggregate)
    {
        var stored = Users.Find(key) ?? throw new InvalidOperationException("Original user must exist.");
        Entry(stored).CurrentValues.SetValues(aggregate);
    }

    void IRepository<HumanUser, Guid>.Delete(HumanUser aggregate) =>
        Users.ToImmutableEntityRepository(this).RemoveImmutable(aggregate);

    Task IRepository<HumanUser, Guid>.DeleteAsync(Guid key, CancellationToken cancellationToken) =>
        this.DeleteByKeyAsync<HumanUser>([key], cancellationToken);
}
