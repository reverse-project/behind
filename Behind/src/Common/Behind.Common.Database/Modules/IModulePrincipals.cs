using Behind.Common;

namespace Behind.Common.Database.Modules;

public interface IModulePrincipals
{
    public sealed record Principal(Guid Id, string Kind, string Label);

    Task<IReadOnlyList<Principal>> FindAsync(Option<string> search, int limit, CancellationToken cancellationToken);
    Task<bool> ExistsAsync(string kind, Guid id, CancellationToken cancellationToken);
    Task<bool> IsMemberAsync(Guid userId, Guid roleId, CancellationToken cancellationToken);
}
