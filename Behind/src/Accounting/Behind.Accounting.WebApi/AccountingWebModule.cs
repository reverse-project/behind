using Behind.Accounting.Common;
using Behind.Accounting.Database;
using Behind.Common.Modules;

namespace Behind.Accounting.WebApi;

public static class AccountingWebModule
{
    public static ModuleDescriptor Descriptor { get; } = AccountingModule.Descriptor with
    {
        Frontend = new ModuleFrontend(typeof(AccountingWebModule).Assembly),
        Database = new ModuleDatabase(typeof(FamilySpaceConfiguration).Assembly)
        {
            SoftDeletedEntities = [typeof(FamilySpaceRow), typeof(FamilyPermissionRow)],
            ReadOnlyEntities = [nameof(FamilySpaceRow), nameof(FamilyPermissionRow)]
        },
        ServiceContributions = [new AuthorizationContribution(), new StoreContribution()]
    };

    private sealed record AuthorizationContribution : IModuleServiceContribution
    {
        public Type ServiceType => typeof(AccountingAuthorization);
    }

    private sealed record StoreContribution : IModuleServiceContribution
    {
        public Type ServiceType => typeof(FamilySpaceStore);
    }
}
