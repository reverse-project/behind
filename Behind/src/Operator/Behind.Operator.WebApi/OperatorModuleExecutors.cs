using System.Collections.Immutable;
using Behind.Common;
using Behind.Common.Modules;
using Behind.Operator.Common;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.Operator.WebApi;

internal static class OperatorModuleExecutors
{
    public static IEnumerable<IOperatorNodeExecutor> Include(
        IEnumerable<IOperatorNodeExecutor> registered, ModuleCatalog modules,
        ModuleAvailability availability, IServiceProvider services)
    {
        foreach (var executor in registered)
        {
            yield return executor;
        }

        foreach (var module in modules.Modules.Where(module => availability.IsEnabled(module.Key)))
        {
            foreach (var contribution in module.ServiceContributions.OfType<OperatorExecutorContribution>())
            {
                if (!typeof(IOperatorNodeExecutor).IsAssignableFrom(contribution.ServiceType))
                {
                    throw new InvalidOperationException($"Operator contribution for '{module.Key}' is not an executor.");
                }
                var executor = (IOperatorNodeExecutor)services.GetRequiredService(contribution.ServiceType);
                yield return new ModuleExecutor(module.Key, executor, availability);
            }
        }
    }

    private sealed class ModuleExecutor(
        string module, IOperatorNodeExecutor executor, ModuleAvailability availability)
        : IOperatorNodeExecutor, IOperatorNodeExecutorAvailability
    {
        public OperatorCapability Capability
        {
            get
            {
                var capability = executor.Capability;
                if (!capability.Reference.Key.StartsWith($"{module}.", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Operator contribution does not belong to module '{module}'.");
                }
                return capability;
            }
        }

        public bool IsAvailable => availability.IsEnabled(module) && OperatorExecutorAvailability.IsAvailable(executor);

        public ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
            OperatorNodeExecution execution, CancellationToken cancellationToken) =>
            executor.ExecuteAsync(execution, cancellationToken);
    }
}
