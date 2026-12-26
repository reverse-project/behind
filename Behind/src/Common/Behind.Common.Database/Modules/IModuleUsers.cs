using Behind.Common;

namespace Behind.Common.Database.Modules;

public interface IModuleUsers
{
    public sealed record Profile(Guid Id, string DisplayName, Option<Guid> PictureId);
    public sealed record PublicAccountLabel(Guid Id, string Label);

    Task<IReadOnlyList<Profile>> Find(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PublicAccountLabel>> SearchPublicLabels(
        string query,
        int limit,
        CancellationToken cancellationToken = default);
}
