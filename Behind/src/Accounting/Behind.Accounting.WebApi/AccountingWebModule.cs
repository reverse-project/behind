using Behind.Accounting.Common;
using Behind.Common.Modules;

namespace Behind.Accounting.WebApi;

public static class AccountingWebModule
{
    public static ModuleDescriptor Descriptor { get; } = AccountingModule.Descriptor with
    {
        Frontend = new ModuleFrontend(typeof(AccountingWebModule).Assembly),
        ServiceContributions = [new AuthorizationContribution()]
    };

    private sealed record AuthorizationContribution : IModuleServiceContribution
    {
        public Type ServiceType => typeof(AccountingAuthorization);
    }
}
