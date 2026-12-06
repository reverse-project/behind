using System.Collections.Immutable;
using System.Data;
using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi;

internal sealed class OperatorFileMetadataExecutor(
    bool graphFiles, bool existsOnly, OperatorStage stage, IOperatorContext context, IModuleFiles files,
    OperatorBuiltInNodeConfiguration configuration) : IOperatorNodeExecutor
{
    public OperatorCapability Capability { get; } = new(
        new OperatorCapabilityReference(
            $"operator.files.{(existsOnly ? "exists" : "info")}-{(graphFiles ? "graph" : "job")}{(stage == OperatorStage.Execution ? ".execution" : "")}",
            new Version(1, 0, 0)),
        $"operator.files.{(existsOnly ? "exists" : "info")}-{(graphFiles ? "graph" : "job")}",
        stage == OperatorStage.DataCollection ? OperatorNodeKind.Query : OperatorNodeKind.Transformer, stage,
        [new OperatorPort("id", OperatorDataType.Text, true)],
        [new OperatorPort("result", existsOnly ? OperatorDataType.Boolean : OperatorDataType.Object, true)],
        ImmutableHashSet.Create(OperatorHost.Web), [OperatorModule.ReadGrant], false, OperatorRetrySafety.Idempotent);

    public async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = OperatorFileScope.FileId(execution);
        await using var transaction = context.Context.Database.CurrentTransaction is null
            ? await context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var parent = await OperatorFileScope.Parent(execution, graphFiles, context, cancellationToken);
        var metadata = await files.GetScoped(
            graphFiles ? OperatorFileListExecutor.GraphFileType : OperatorFileListExecutor.RunFileType,
            parent, id, cancellationToken);
        OperatorValue result = existsOnly
            ? new OperatorBoolean(metadata.Match(() => false, _ => true))
            : metadata.Match(
                () => throw new OperatorExecutionException("operator.files.unavailable", "The file is unavailable."),
                file =>
                {
                    if (OperatorFileScope.MetadataTextLength(file) > configuration.MaximumTextCharacters)
                    {
                        throw new OperatorExecutionException("operator.resource.limit", "File metadata exceeds the configured text limit.");
                    }
                    return OperatorFileScope.Metadata(file);
                });
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return Valid(ImmutableDictionary<string, OperatorValue>.Empty.Add("result", result));
    }
}
