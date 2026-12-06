namespace Behind.Common.WebApi;

public interface IModuleServiceUserAuthorization
{
    Task<bool> HoldsGrants(Guid userId, IReadOnlyCollection<string> grants, CancellationToken cancellationToken);
}
