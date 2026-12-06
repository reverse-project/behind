using System.Collections.Immutable;
using System.Data;
using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi;

internal sealed class OperatorFileDeleteExecutor(bool graphFiles, IOperatorContext context, IModuleFiles files)
    : IOperatorNodeExecutor
{
    public OperatorCapability Capability { get; } = new(
        new OperatorCapabilityReference($"operator.files.delete-{(graphFiles ? "graph" : "job")}", new Version(1, 0, 0)),
        $"operator.files.delete-{(graphFiles ? "graph" : "job")}",
        OperatorNodeKind.EntityOperation, OperatorStage.Execution,
        [new OperatorPort("id", OperatorDataType.Text, true)],
        [new OperatorPort("result", OperatorDataType.Boolean, true)],
        ImmutableHashSet.Create(OperatorHost.Web),
        [OperatorModule.ReadGrant, OperatorModule.WriteGrant, OperatorModule.DeleteGrant],
        true, OperatorRetrySafety.Never);

    public async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var id = OperatorFileScope.FileId(execution);
        if (context.Context.Database.CurrentTransaction is { } current
            && current.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
        {
            throw new InvalidOperationException("Operator file deletion requires a serializable transaction.");
        }
        await using var transaction = context.Context.Database.CurrentTransaction is null
            ? await context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var parent = await OperatorFileScope.Parent(execution, graphFiles, context, cancellationToken);
        var type = graphFiles ? OperatorFileListExecutor.GraphFileType : OperatorFileListExecutor.RunFileType;
        if (!await files.DeleteScopedFile(type, parent, id, cancellationToken))
        {
            throw new OperatorExecutionException("operator.files.unavailable", "The file is unavailable.");
        }
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return Valid(ImmutableDictionary<string, OperatorValue>.Empty.Add("result", new OperatorBoolean(true)));
    }
}
