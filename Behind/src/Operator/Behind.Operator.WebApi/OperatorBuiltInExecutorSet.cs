using System.Collections.Immutable;
using Behind.Common;
using Behind.Operator.Common;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi;

internal sealed class OperatorBuiltInExecutorSet
{
    public OperatorBuiltInExecutorSet(
        IOptionsSnapshot<OperatorBuiltInNodeConfiguration> configuration,
        IOperatorSecretStore secretStore)
    {
        Executors = OperatorBuiltInNodeExecutors.CreateAll(Some(secretStore), Some(configuration.Value));
    }

    public ImmutableArray<IOperatorNodeExecutor> Executors { get; }
}
