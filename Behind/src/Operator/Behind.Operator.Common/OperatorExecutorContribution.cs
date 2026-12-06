using Behind.Common.Modules;

namespace Behind.Operator.Common;

public sealed record OperatorExecutorContribution(Type ServiceType) : IModuleServiceContribution
{
    public static OperatorExecutorContribution For<T>() where T : class, IOperatorNodeExecutor => new(typeof(T));
}
