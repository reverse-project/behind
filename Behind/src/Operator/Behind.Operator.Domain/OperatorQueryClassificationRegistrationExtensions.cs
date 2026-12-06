using Behind.Operator.Common;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.Operator.Domain;

public static class OperatorQueryClassificationRegistrationExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddOperatorQueryAndClassificationExecutors() =>
            services.AddOperatorQueryAndClassificationExecutors(OperatorClassificationExecutionOptions.Default);

        public IServiceCollection AddOperatorQueryAndClassificationExecutors(
            OperatorClassificationExecutionOptions classificationOptions)
        {
            services.AddSingleton(classificationOptions);
            services.AddTransient<IOperatorNodeExecutor, OperatorQueryNodeExecutor>();
            services.AddTransient<IOperatorNodeExecutor, OperatorClassificationMappingExecutor>();
            services.AddTransient<IOperatorNodeExecutor, OperatorClassificationRuleExecutor>();
            services.AddTransient<IOperatorNodeExecutor, OperatorClassificationIgnoreExecutor>();
            return services;
        }
    }
}
