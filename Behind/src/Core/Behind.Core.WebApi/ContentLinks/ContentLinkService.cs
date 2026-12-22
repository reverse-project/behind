using Behind.Common.WebApi.ContentLinks;
using Behind.Common.Database;
using Behind.Core.Database;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;

namespace Behind.Core.WebApi.ContentLinks;

public sealed class ContentLinkService(
    AbstractCoreContext context,
    ContentLinkProviderCatalog providers) : IContentLinks
{
    public const int MaxLinksPerOwner = ContentLinkLimits.MaxLinksPerOwner;
    public const int MaxOwnerIdsPerRequest = 100;
    public const int MaxSearchResults = 50;
    public const int MaxSearchLength = 200;

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<ContentLinkTargetInfo>>> Resolve(
        string ownerModuleKey,
        string ownerResourceKind,
        IReadOnlyCollection<Guid> ownerResourceIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ownerResourceIds);
        if (ownerResourceIds.Count > MaxOwnerIdsPerRequest)
        {
            throw new ArgumentOutOfRangeException(nameof(ownerResourceIds), $"At most {MaxOwnerIdsPerRequest} owners can be resolved at once.");
        }

        var ownerIds = ownerResourceIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        var result = ownerIds.ToDictionary(id => id, _ => new List<ContentLinkTargetInfo>());
        if (ownerIds.Length == 0)
        {
            return result.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<ContentLinkTargetInfo>)pair.Value);
        }

        var rows = await context.ContentLinks
            .Where(link => link.OwnerModuleKey == ownerModuleKey
                && link.OwnerResourceKind == ownerResourceKind
                && ownerIds.Contains(link.OwnerResourceId))
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var resolved = new Dictionary<ContentLinkTarget, ContentLinkTargetInfo>();
        foreach (var group in rows
                     .Select(row => (Row: row, Target: ToTarget(row)))
                     .Where(pair => providers.TryGet(
                         pair.Target.ModuleKey,
                         pair.Target.ResourceKind,
                         out _))
                     .GroupBy(pair =>
                     {
                         providers.TryGet(pair.Target.ModuleKey, pair.Target.ResourceKind, out var provider);
                         return provider;
                     }))
        {
            var targets = group.Select(pair => pair.Target).Distinct().ToArray();
            var details = await group.Key.Resolve(targets, cancellationToken);
            foreach (var info in details)
            {
                if (targets.Contains(info.Target) && IsValidInfo(group.Key, info))
                {
                    resolved.TryAdd(info.Target, info);
                }
            }
        }

        foreach (var row in rows)
        {
            var target = ToTarget(row);
            if (resolved.TryGetValue(target, out var info))
            {
                result[row.OwnerResourceId].Add(info);
            }
        }

        return result.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<ContentLinkTargetInfo>)pair.Value
                .OrderBy(info => info.Target.ModuleKey, StringComparer.Ordinal)
                .ThenBy(info => info.Target.ResourceKind, StringComparer.Ordinal)
                .ThenBy(info => info.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(info => info.Target.ResourceId)
                .ToArray());
    }

    public async Task<IReadOnlyList<ContentLinkTargetInfo>> Search(
        string moduleKey,
        string resourceKind,
        string query,
        int limit = 20,
        CancellationToken cancellationToken = default)
    {
        if (!providers.TryGet(moduleKey, resourceKind, out var provider)
            || string.IsNullOrWhiteSpace(query)
            || query.Length > MaxSearchLength)
        {
            return [];
        }

        var results = await provider.Search(
            resourceKind,
            query.Trim(),
            Math.Clamp(limit, 1, MaxSearchResults),
            cancellationToken);
        return results
            .Where(info => IsValidInfo(provider, info)
                && info.Target.ModuleKey == moduleKey
                && info.Target.ResourceKind == resourceKind)
            .DistinctBy(info => info.Target)
            .Take(Math.Clamp(limit, 1, MaxSearchResults))
            .ToArray();
    }

    public async Task<bool> Add(
        ContentLinkOwner owner,
        ContentLinkTarget target,
        CancellationToken cancellationToken = default)
    {
        if (owner is null
            || target is null
            || !IsValidKey(owner.ModuleKey, owner.ResourceKind, owner.ResourceId)
            || !IsValidTarget(target)
            || !providers.TryGet(target.ModuleKey, target.ResourceKind, out var provider))
        {
            return false;
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        var details = await provider.Resolve([target], cancellationToken);
        if (!details.Any(info => info.Target == target && IsValidInfo(provider, info)))
        {
            return false;
        }

        var existing = await context.ContentLinks.AnyAsync(link =>
                link.OwnerModuleKey == owner.ModuleKey
                && link.OwnerResourceKind == owner.ResourceKind
                && link.OwnerResourceId == owner.ResourceId
                && link.TargetModuleKey == target.ModuleKey
                && link.TargetResourceKind == target.ResourceKind
                && link.TargetResourceId == target.ResourceId
                && link.TargetVersion == (target.Version ?? 0),
            cancellationToken);
        if (existing)
        {
            await transaction.CommitAsync(cancellationToken);
            return true;
        }

        var count = await context.ContentLinks.CountAsync(link =>
                link.OwnerModuleKey == owner.ModuleKey
                && link.OwnerResourceKind == owner.ResourceKind
                && link.OwnerResourceId == owner.ResourceId,
            cancellationToken);
        if (count >= MaxLinksPerOwner)
        {
            return false;
        }

        context.ContentLinks.Add(new ContentLink(
            owner.ModuleKey,
            owner.ResourceKind,
            owner.ResourceId,
            target.ModuleKey,
            target.ResourceKind,
            target.ResourceId,
            target.Version ?? 0));
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> Remove(
        ContentLinkOwner owner,
        ContentLinkTarget target,
        CancellationToken cancellationToken = default)
    {
        if (owner is null
            || target is null
            || !IsValidKey(owner.ModuleKey, owner.ResourceKind, owner.ResourceId)
            || !IsValidTarget(target))
        {
            return false;
        }

        await using var transaction = await DatabaseTransactions.BeginSerializable(context, cancellationToken);
        var existing = await context.ContentLinks
            .Where(link => link.OwnerModuleKey == owner.ModuleKey
                && link.OwnerResourceKind == owner.ResourceKind
                && link.OwnerResourceId == owner.ResourceId
                && link.TargetModuleKey == target.ModuleKey
                && link.TargetResourceKind == target.ResourceKind
                && link.TargetResourceId == target.ResourceId
                && link.TargetVersion == (target.Version ?? 0))
            .ToListAsync(cancellationToken);
        if (existing.Count > 0)
        {
            context.ContentLinks.RemoveRange(existing);
            await context.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<bool> Replace(
        ContentLinkOwner owner,
        IReadOnlyCollection<ContentLinkTarget> targets,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(targets);
        if (!IsValidKey(owner.ModuleKey, owner.ResourceKind, owner.ResourceId)
            || targets.Count > MaxLinksPerOwner
            || targets.Any(target => !IsValidTarget(target))
            || targets.Distinct().Count() != targets.Count)
        {
            return false;
        }

        var groupedTargets = targets
            .GroupBy(target => providers.TryGet(target.ModuleKey, target.ResourceKind, out var provider)
                ? provider
                : null)
            .ToArray();
        if (groupedTargets.Any(group => group.Key is null))
        {
            return false;
        }

        var resolved = new HashSet<ContentLinkTarget>();
        foreach (var group in groupedTargets)
        {
            var provider = group.Key!;
            var requested = group.ToArray();
            var details = await provider.Resolve(requested, cancellationToken);
            foreach (var info in details)
            {
                if (requested.Contains(info.Target) && IsValidInfo(provider, info))
                {
                    resolved.Add(info.Target);
                }
            }
        }

        if (resolved.Count != targets.Count)
        {
            return false;
        }

        var existing = await context.ContentLinks
            .Where(link => link.OwnerModuleKey == owner.ModuleKey
                && link.OwnerResourceKind == owner.ResourceKind
                && link.OwnerResourceId == owner.ResourceId)
            .ToListAsync(cancellationToken);
        context.ContentLinks.RemoveRange(existing);
        context.ContentLinks.AddRange(targets.Select(target => new ContentLink(
            owner.ModuleKey,
            owner.ResourceKind,
            owner.ResourceId,
            target.ModuleKey,
            target.ResourceKind,
            target.ResourceId,
            target.Version ?? 0)));
        await context.SaveChangesAsync(cancellationToken);
        return true;
    }

    private static ContentLinkTarget ToTarget(ContentLink link) =>
        new(
            link.TargetModuleKey,
            link.TargetResourceKind,
            link.TargetResourceId,
            link.TargetVersion == 0 ? null : link.TargetVersion);

    private static bool IsValidInfo(IContentLinkProvider provider, ContentLinkTargetInfo info) =>
        IsValidTarget(info.Target)
        && info.Target.ModuleKey == provider.ModuleKey
        && provider.ResourceKinds.Contains(info.Target.ResourceKind, StringComparer.Ordinal)
        && !string.IsNullOrWhiteSpace(info.Title)
        && info.Title.Length <= 200
        && IsSafeUrl(info.Url);

    private static bool IsValidTarget(ContentLinkTarget target) =>
        IsValidKey(target.ModuleKey, target.ResourceKind, target.ResourceId)
        && target.Version is null or > 0;

    private static bool IsValidKey(string moduleKey, string resourceKind, Guid resourceId) =>
        !string.IsNullOrWhiteSpace(moduleKey)
        && moduleKey.Length <= 128
        && !string.IsNullOrWhiteSpace(resourceKind)
        && resourceKind.Length <= 128
        && resourceId != Guid.Empty;

    private static bool IsSafeUrl(string url) =>
        !string.IsNullOrWhiteSpace(url)
        && url.Length <= 2048
        && !url.Any(char.IsControl)
        && !url.Contains('\\')
        && (url.StartsWith("/", StringComparison.Ordinal) && !url.StartsWith("//", StringComparison.Ordinal)
            || url.StartsWith("#/", StringComparison.Ordinal));
}
