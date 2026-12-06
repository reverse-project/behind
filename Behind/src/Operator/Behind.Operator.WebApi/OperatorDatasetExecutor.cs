using System.Collections.Immutable;
using Behind.Common;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi;

internal sealed class OperatorDatasetExecutor(
    OperatorDataModel model, OperatorDatasetOperation operation, OperatorDataCommands data) : IOperatorNodeExecutor
{
    public OperatorCapability Capability { get; } = OperatorDatasetCapabilities.Create(model, operation);

    public async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        if (operation == OperatorDatasetOperation.Write)
        {
            var result = await data.Save(model.Id, execution.Inputs, cancellationToken);
            return result switch
            {
                OperatorDataSaveResult.Saved => Valid(execution.Inputs),
                OperatorDataSaveResult.Invalid => Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.dataset.invalid")),
                OperatorDataSaveResult.NotFound => Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.dataset.unavailable")),
                OperatorDataSaveResult.Conflict => Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.dataset.conflict")),
                _ => throw new InvalidOperationException("Unknown dataset save result.")
            };
        }

        var read = await data.Find(model.Id, execution.Inputs, cancellationToken);
        if (read is not OperatorDataReadResult.Found found)
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error(read is OperatorDataReadResult.Invalid
                ? "operator.dataset.invalid" : "operator.dataset.notFound"));
        }
        var values = found.Record.Values;
        if (values.Any(value => !model.Fields.Any(field => field.Name == value.Key && field.Type == value.Value.Type))
            || model.Fields.Any(field => field.Required && !values.ContainsKey(field.Name)))
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.dataset.schemaMismatch"));
        }
        return Valid(values);
    }

    public static IEnumerable<IOperatorNodeExecutor> CreateAll(
        OperatorResolvedGraph graph, OperatorDataCommands commands) =>
        graph.Entities.Where(entity => entity.Definition is OperatorDataModelDefinition)
            .SelectMany(entity =>
            {
                var definition = (OperatorDataModelDefinition)entity.Definition;
                var model = new OperatorDataModel(entity.Id, entity.Name, definition.Fields);
                return Enum.GetValues<OperatorDatasetOperation>()
                    .Select(operation => (IOperatorNodeExecutor)new OperatorDatasetExecutor(model, operation, commands));
            });
}
