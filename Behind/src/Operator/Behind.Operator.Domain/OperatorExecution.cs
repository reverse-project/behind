using System.Collections.Immutable;
using Behind.Operator.Common;

namespace Behind.Operator.Domain;

public sealed record OperatorScopeExecution(
    ImmutableArray<Guid> InvocationPath,
    OperatorRun Run,
    ImmutableDictionary<string, OperatorValue> Outputs);

public sealed record OperatorExecutionResult(OperatorScopeExecution Root, ImmutableArray<OperatorScopeExecution> Children)
{
    public OperatorRun Run => Root.Run;
}
