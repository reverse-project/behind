using Behind.Operator.Common;
using Behind.Operator.Domain;
using Behind.Operator.Http;

namespace Behind.Operator.WebApi;

internal static class OperatorExecutorAvailability
{
    public static bool IsAvailable(IOperatorNodeExecutor executor) => executor switch
    {
        OperatorHttpExecutor http => http.IsAvailable,
        OperatorQueryNodeExecutor query => query.IsAvailable,
        _ => true
    };
}
