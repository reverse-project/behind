using Behind.Common;

namespace Behind.Operator.Common;

public sealed record OperatorIntegrationRequest(
    string OperationKey,
    OperatorObject Parameters,
    OperatorRunContext Context,
    string IdempotencyKey);

public interface IOperatorIntegration
{
    string IntegrationKey { get; }

    bool SupportsReadOnlyOperation(string operationKey);

    ValueTask<Validation<OperatorValue>> ExecuteAsync(
        OperatorIntegrationRequest request,
        CancellationToken cancellationToken);
}
