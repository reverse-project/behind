using Behind.Common;

namespace Behind.Core.Database;

public interface IOidcAccountStore
{
    Task<Option<Guid>> FindUser(
        string providerId,
        string issuer,
        string subject,
        CancellationToken cancellationToken);

    Task Link(
        Guid userId,
        string providerId,
        string issuer,
        string subject,
        CancellationToken cancellationToken);

    Task<bool> CreateAndLinkAtomically(
        Func<Task<bool>> create,
        Guid userId,
        string providerId,
        string issuer,
        string subject,
        CancellationToken cancellationToken);

    Task SynchronizeRoles(
        Guid userId,
        string providerId,
        IReadOnlyList<string> mappedRoleNames,
        IReadOnlyList<string> autoRoleNames,
        CancellationToken cancellationToken);
}
