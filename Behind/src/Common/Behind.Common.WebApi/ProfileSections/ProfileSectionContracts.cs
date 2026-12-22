using Behind.Common.Modules;

namespace Behind.Common.WebApi.ProfileSections;

/// <summary>A public profile section supplied by an installed module.</summary>
public sealed record ProfileSection(string TitleKey, IReadOnlyList<ProfileSectionItem> Items);

/// <summary>A profile section entry and its optional nested entries.</summary>
public sealed record ProfileSectionItem(
    string Title,
    string? Url,
    IReadOnlyList<ProfileSectionItem> Children);

public interface IProfileSectionProvider : IModuleServiceContribution
{
    Type IModuleServiceContribution.ServiceType => GetType();

    Task<IReadOnlyList<ProfileSection>> GetSections(Guid userId, CancellationToken cancellationToken);
}
