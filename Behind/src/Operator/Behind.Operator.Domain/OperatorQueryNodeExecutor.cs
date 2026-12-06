using System.Collections.Immutable;
using Behind.Common;
using Behind.Operator.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Domain;

public sealed class OperatorQueryNodeExecutor : IOperatorNodeExecutor, IOperatorNodeExecutorAvailability
{
    public const string IntegrationInput = "integration";
    public const string OperationInput = "operation";
    public const string ParametersInput = "parameters";
    public const string RecordsOutput = "records";

    private readonly ImmutableDictionary<string, IOperatorIntegration> _integrations;

    public OperatorQueryNodeExecutor(IEnumerable<IOperatorIntegration> integrations)
    {
        _integrations = integrations.ToImmutableDictionary(integration => integration.IntegrationKey, StringComparer.Ordinal);
    }

    public OperatorCapability Capability { get; } = new(
        new OperatorCapabilityReference("operator.query.integration", new Version(1, 0, 0)),
        "operator.query.integration",
        OperatorNodeKind.Query,
        OperatorStage.DataCollection,
        [
            new OperatorPort(IntegrationInput, OperatorDataType.Text, true),
            new OperatorPort(OperationInput, OperatorDataType.Text, true),
            new OperatorPort(ParametersInput, OperatorDataType.Object, true)
        ],
        [new OperatorPort(RecordsOutput, OperatorDataType.List, true)],
        ImmutableHashSet.Create(OperatorHost.Web, OperatorHost.Console),
        ["Operator.Read"],
        false,
        OperatorRetrySafety.Idempotent);

    public bool IsAvailable => !_integrations.IsEmpty;

    public async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!TryReadText(execution.Inputs, IntegrationInput, out var integrationKey)
            || !TryReadText(execution.Inputs, OperationInput, out var operationKey)
            || !execution.Inputs.TryGetValue(ParametersInput, out var parametersValue)
            || parametersValue is not OperatorObject parameters
            || execution.Inputs.Count != Capability.Inputs.Length
            || !IsIdentifier(integrationKey)
            || !IsIdentifier(operationKey))
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.query.input.invalid"));
        }

        if (!_integrations.TryGetValue(integrationKey, out var integration))
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.query.operation.unavailable"));
        }

        if (!integration.SupportsReadOnlyOperation(operationKey))
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.query.operation.unavailable"));
        }

        Validation<OperatorValue> result;
        try
        {
            result = await integration.ExecuteAsync(
                new OperatorIntegrationRequest(operationKey, parameters, execution.Context, execution.IdempotencyKey),
                cancellationToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new OperatorExecutionException(
                "operator.query.integration.cancelled",
                "The integration cancelled without cancelling the execution.");
        }

        return result.Bind(value =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (value is not OperatorList records
                || records.Values.IsDefault
                || records.Values.Any(item => item is not OperatorObject))
            {
                return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.query.result.invalid"));
            }

            return ImmutableDictionary<string, OperatorValue>.Empty
                .Add(RecordsOutput, records);
        });
    }

    private static bool TryReadText(
        ImmutableDictionary<string, OperatorValue> inputs,
        string name,
        out string value)
    {
        if (inputs.TryGetValue(name, out var item) && item is OperatorText text)
        {
            value = text.Value;
            return true;
        }

        value = string.Empty;
        return false;
    }

    private static bool IsIdentifier(string value) =>
        value.Length > 0
        && (char.IsAsciiLetterOrDigit(value[0]))
        && value.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-');
}
