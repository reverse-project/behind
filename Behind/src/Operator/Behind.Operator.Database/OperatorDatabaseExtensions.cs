using Behind.Common.Database.Modules;
using Behind.Operator.Database.Commands;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.Operator.Database;

public static class OperatorDatabaseExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddOperatorDatabase() => services
            .AddModuleContext<IOperatorContext>()
            .AddScoped<OperatorGraphCommands>()
            .AddScoped<OperatorRunCommands>()
            .AddScoped<IAuditLabelSource, OperatorAuditLabelSource>();
    }
}
