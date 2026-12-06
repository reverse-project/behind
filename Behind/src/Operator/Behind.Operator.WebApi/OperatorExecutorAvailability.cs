using Behind.Operator.Common;

namespace Behind.Operator.WebApi;

internal static class OperatorExecutorAvailability
{
    public static bool IsAvailable(IOperatorNodeExecutor executor) =>
        executor is not IOperatorNodeExecutorAvailability availability || availability.IsAvailable;
}
