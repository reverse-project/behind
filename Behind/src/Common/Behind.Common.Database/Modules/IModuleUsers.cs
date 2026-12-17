using Behind.Common;

namespace Behind.Common.Database.Modules;

public interface IModuleUsers
{
    public sealed record Profile(Guid Id, string DisplayName, Option<Guid> PictureId);

    Task<IReadOnlyList<Profile>> Find(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);
}
