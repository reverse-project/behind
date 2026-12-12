using Behind.Common.Database.Modules;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.Accounting.Database;

public static class AccountingDatabaseExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddAccountingDatabase() =>
            services.AddModuleContext<IAccountingContext>()
                .AddScoped<IAuditLabelSource, AccountingAuditLabelSource>();
    }
}
