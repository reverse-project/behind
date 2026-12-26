using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Reflection;

namespace Behind.Core.Database;

public sealed record TransferMigrationProvider(
    string Name,
    Func<IServiceProvider, string, TransferCoreMigration> Create);

public sealed class TransferCoreMigration(
    ICoreDatabaseMigrator migrator,
    AbstractCoreContext core,
    AbstractVersioningContext versioning) : IAsyncDisposable
{
    public ICoreDatabaseMigrator Migrator { get; } = migrator;
    public AbstractVersioningContext Versioning { get; } = versioning;

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Versioning.DisposeAsync();
        }
        finally
        {
            await core.DisposeAsync();
        }
    }
}

public sealed record TransferModuleMigrationProvider(
    string Name,
    string Module,
    Func<IServiceProvider, string, TransferModuleMigration> Create);

public sealed class TransferModuleMigration(IModuleMigrator migrator, DbContext context) : IAsyncDisposable
{
    public IModuleMigrator Migrator { get; } = migrator;

    public ValueTask DisposeAsync() => context.DisposeAsync();
}

public static class TransferMigrationProviderExtensions
{
    public static IServiceCollection AddTransferModuleMigrationProvider(
        IServiceCollection services,
        string name,
        ModuleDescriptor module,
        Type contextType,
        DatabaseProviderOptions provider)
    {
        var method = typeof(TransferMigrationProviderExtensions).GetMethods(BindingFlags.Public | BindingFlags.Static)
            .Single(candidate =>
                candidate.Name == nameof(AddTransferModuleMigrationProvider)
                && candidate.IsGenericMethodDefinition);
        method.MakeGenericMethod(contextType).Invoke(null, [services, name, module, provider]);
        return services;
    }

    extension(IServiceCollection services)
    {
        public IServiceCollection AddTransferMigrationProvider<TCore, TVersioning, TMigrator>(
            string name,
            DatabaseProviderOptions provider)
            where TCore : AbstractCoreContext
            where TVersioning : AbstractVersioningContext
            where TMigrator : class, ICoreDatabaseMigrator
        {
            if (services.Any(descriptor => descriptor.ImplementationInstance is TransferMigrationProvider registered
                && registered.Name == name))
            {
                return services;
            }

            return services.AddSingleton(new TransferMigrationProvider(name, (serviceProvider, connectionString) =>
            {
                var coreOptions = new DbContextOptionsBuilder<TCore>();
                provider.UseCore(coreOptions, connectionString);
                var versioningOptions = new DbContextOptionsBuilder<TVersioning>();
                provider.UseVersioning(versioningOptions, connectionString);
                var core = ActivatorUtilities.CreateInstance<TCore>(serviceProvider, coreOptions.Options);
                try
                {
                    var versioning = ActivatorUtilities.CreateInstance<TVersioning>(serviceProvider, versioningOptions.Options);
                    try
                    {
                        var migrator = ActivatorUtilities.CreateInstance<TMigrator>(serviceProvider, core);
                        return new TransferCoreMigration(migrator, core, versioning);
                    }
                    catch
                    {
                        versioning.Dispose();
                        throw;
                    }
                }
                catch
                {
                    core.Dispose();
                    throw;
                }
            }));
        }

        public IServiceCollection AddTransferModuleMigrationProvider<TContext>(
            string name,
            ModuleDescriptor module,
            DatabaseProviderOptions provider)
            where TContext : DbContext
        {
            if (services.Any(descriptor => descriptor.ImplementationInstance is TransferModuleMigrationProvider registered
                && registered.Name == name && registered.Module == module.Key))
            {
                return services;
            }

            return services.AddSingleton(new TransferModuleMigrationProvider(name, module.Key, (serviceProvider, connectionString) =>
            {
                var options = new DbContextOptionsBuilder<TContext>();
                provider.UseModule(options, connectionString, module.MigrationsHistoryTable);
                var context = ActivatorUtilities.CreateInstance<TContext>(serviceProvider, options.Options);
                return new TransferModuleMigration(new ContextModuleMigrator<TContext>(module.Key, context), context);
            }));
        }
    }
}
