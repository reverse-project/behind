using Behind.Operator.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Behind.Operator.Http;

public static class OperatorHttpRegistrationExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddOperatorHttpExecutor()
        {
            services.AddOptions<OperatorHttpConfiguration>();
            services.AddTransient<IOperatorNodeExecutor, OperatorHttpExecutor>();
            return services;
        }
    }
}
