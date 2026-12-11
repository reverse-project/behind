namespace Behind.Common.Database.Modules;

public interface IModuleFamilyRelationships
{
    Task<bool> IsActiveMember(Guid primaryUserId, Guid userId, CancellationToken cancellationToken = default);
}
