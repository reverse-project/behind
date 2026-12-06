using System.Text.Json;
using Behind.Common.Database.Modules;
using Behind.Operator.Database;
using Microsoft.EntityFrameworkCore;

namespace Behind.Operator.WebApi;

public sealed record OperatorSecretOwner(string Kind, Guid Id)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => Kind is "user" or "role" && Id != Guid.Empty;
}

public sealed class OperatorSecretAccess(IOperatorContext context, IModulePrincipals principals)
{
    public async Task<bool> CanModifyEntity(Guid id, Guid? userId, CancellationToken cancellationToken)
    {
        var secret = await context.Context.Set<OperatorSecretRecord>().AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        return secret is null || await CanAccess(secret, userId, cancellationToken);
    }

    public async Task<bool> CanAccess(OperatorSecretRecord secret, Guid? userId, CancellationToken cancellationToken)
    {
        var owners = JsonSerializer.Deserialize<OperatorSecretOwner[]>(secret.OwnersJson);
        if (owners is null || owners.Any(owner => owner is null || !owner.IsValid))
        {
            throw new JsonException("Invalid secret fixture owners.");
        }
        if (owners.Length == 0) { return true; }
        if (userId is null || userId == Guid.Empty) { return false; }
        foreach (var owner in owners)
        {
            if (owner.Kind == "user" && owner.Id == userId &&
                await principals.ExistsAsync("user", owner.Id, cancellationToken) ||
                owner.Kind == "role" && await principals.IsMemberAsync(userId.Value, owner.Id, cancellationToken))
            {
                return true;
            }
        }
        return false;
    }

    public async Task<bool> ValidateOwners(IReadOnlyCollection<OperatorSecretOwner> owners, CancellationToken cancellationToken)
    {
        if (owners.Any(owner => owner is null || !owner.IsValid) || owners.Distinct().Count() != owners.Count)
        {
            return false;
        }
        foreach (var owner in owners)
        {
            if (!await principals.ExistsAsync(owner.Kind, owner.Id, cancellationToken)) { return false; }
        }
        return true;
    }
}
