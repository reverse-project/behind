using Behind.Common.Modules;
using Behind.Common.WebApi.ContentLinks;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.Core.WebApi.ContentLinks;

public sealed class ContentLinkProviderCatalog
{
    private readonly Dictionary<(string ModuleKey, string ResourceKind), IContentLinkProvider> _providers = [];

    public ContentLinkProviderCatalog(
        ModuleCatalog modules,
        ModuleAvailability availability,
        IServiceProvider services)
    {
        foreach (var module in availability.Active(modules).Modules)
        {
            foreach (var contribution in module.ServiceContributions
                         .Where(item => typeof(IContentLinkProvider).IsAssignableFrom(item.ServiceType)))
            {
                var provider = services.GetRequiredService(contribution.ServiceType) as IContentLinkProvider
                    ?? throw new InvalidOperationException(
                        $"Content-link provider '{contribution.ServiceType}' does not implement {nameof(IContentLinkProvider)}.");

                if (!string.Equals(provider.ModuleKey, module.Key, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"Content-link provider '{contribution.ServiceType}' must use its module key '{module.Key}'.");
                }

                foreach (var resourceKind in provider.ResourceKinds)
                {
                    if (string.IsNullOrWhiteSpace(resourceKind)
                        || resourceKind.Length > 128
                        || !_providers.TryAdd((module.Key, resourceKind), provider))
                    {
                        throw new InvalidOperationException(
                            $"Module '{module.Key}' has an invalid or duplicate content-link resource kind '{resourceKind}'.");
                    }
                }
            }
        }
    }

    public bool TryGet(string moduleKey, string resourceKind, out IContentLinkProvider provider) =>
        _providers.TryGetValue((moduleKey, resourceKind), out provider!);
}
