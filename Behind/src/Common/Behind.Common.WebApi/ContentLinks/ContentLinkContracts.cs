using Behind.Common.Modules;

namespace Behind.Common.WebApi.ContentLinks;

public static class ContentLinkLimits
{
    public const int MaxLinksPerOwner = 50;
}

public sealed record ContentLinkOwner(string ModuleKey, string ResourceKind, Guid ResourceId);

public sealed record ContentLinkTarget(
    string ModuleKey,
    string ResourceKind,
    Guid ResourceId,
    long? Version = null);

public sealed record ContentLinkTargetInfo(ContentLinkTarget Target, string Title, string Url);

public interface IContentLinkProvider : IModuleServiceContribution
{
    Type IModuleServiceContribution.ServiceType => GetType();

    string ModuleKey { get; }

    IReadOnlyCollection<string> ResourceKinds { get; }

    Task<IReadOnlyList<ContentLinkTargetInfo>> Resolve(
        IReadOnlyCollection<ContentLinkTarget> targets,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ContentLinkTargetInfo>> Search(
        string resourceKind,
        string query,
        int limit,
        CancellationToken cancellationToken);
}

public interface IContentLinks
{
    Task<IReadOnlyDictionary<Guid, IReadOnlyList<ContentLinkTargetInfo>>> Resolve(
        string ownerModuleKey,
        string ownerResourceKind,
        IReadOnlyCollection<Guid> ownerResourceIds,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ContentLinkTargetInfo>> Search(
        string moduleKey,
        string resourceKind,
        string query,
        int limit = 20,
        CancellationToken cancellationToken = default);

    Task<bool> Add(
        ContentLinkOwner owner,
        ContentLinkTarget target,
        CancellationToken cancellationToken = default);

    Task<bool> Remove(
        ContentLinkOwner owner,
        ContentLinkTarget target,
        CancellationToken cancellationToken = default);

    Task<bool> Replace(
        ContentLinkOwner owner,
        IReadOnlyCollection<ContentLinkTarget> targets,
        CancellationToken cancellationToken = default);
}
