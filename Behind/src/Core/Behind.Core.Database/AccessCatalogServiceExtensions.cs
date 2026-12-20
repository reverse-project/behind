using Behind.Common.Modules;
using Behind.Core.Domain;
using Behind.Core.Domain.BusinessLogicAdapters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Behind.Core.Database;

public static class AccessCatalogServiceExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddAccessCatalog()
        {
            services.AddModuleCatalog();
            services.TryAddSingleton(provider =>
            {
                var modules = provider.GetRequiredService<ModuleCatalog>();
                var menuConflicts = BuiltInMenus.Conflicts(modules);
                if (menuConflicts.Count > 0)
                {
                    throw new InvalidOperationException($"Invalid modules: {string.Join("; ", menuConflicts)}");
                }

                return AccessCatalog.From(modules).Match(
                    errors => throw new InvalidOperationException($"Invalid modules: {string.Join("; ", errors)}"),
                    catalog => catalog);
            });
            services.TryAddSingleton(provider =>
                BuiltInAccessPersistence.From(provider.GetRequiredService<AccessCatalog>()));

            return services;
        }
    }
}
