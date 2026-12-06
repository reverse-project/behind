using System.Collections.Immutable;
using System.Data;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi;

internal sealed class OperatorFileListExecutor(
    bool graphFiles, OperatorStage stage, IOperatorContext context, IModuleFiles files,
    OperatorBuiltInNodeConfiguration configuration) : IOperatorNodeExecutor
{
    public const string GraphFileType = OperatorFileTypes.GraphFiles;
    public const string RunFileType = OperatorFileTypes.RunFiles;

    public OperatorCapability Capability { get; } = new(
        new OperatorCapabilityReference(
            $"operator.files.list-{(graphFiles ? "graph" : "job")}{(stage == OperatorStage.Execution ? ".execution" : "")}",
            new Version(1, 0, 0)),
        $"operator.files.list-{(graphFiles ? "graph" : "job")}",
        stage == OperatorStage.DataCollection ? OperatorNodeKind.Query : OperatorNodeKind.Transformer, stage,
        [new OperatorPort("page", OperatorDataType.Number, false),
            new OperatorPort("pageSize", OperatorDataType.Number, false)],
        [new OperatorPort("result", OperatorDataType.List, true),
            new OperatorPort("total", OperatorDataType.Number, true)],
        ImmutableHashSet.Create(OperatorHost.Web), [OperatorModule.ReadGrant], false, OperatorRetrySafety.Idempotent);

    public async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var page = Number(execution, "page", 1, int.MaxValue);
        var maximumPageSize = Math.Min(configuration.MaximumFileEntriesPerPage, configuration.MaximumListItems);
        var size = Number(execution, "pageSize", maximumPageSize, maximumPageSize);
        if ((long)(page - 1) * size > int.MaxValue)
        {
            throw new OperatorExecutionException("operator.files.page", "The requested file page is out of range.");
        }

        await using var transaction = context.Context.Database.CurrentTransaction is null
            ? await context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var parent = await OperatorFileScope.Parent(execution, graphFiles, context, cancellationToken);

        var result = await files.ListScoped(graphFiles ? GraphFileType : RunFileType,
            parent, new Flipper(page, size), cancellationToken);
        var entries = result.Results.Match(() => [], rows => rows.ToArray());
        var count = 0L;
        var values = ImmutableArray.CreateBuilder<OperatorValue>(entries.Length);
        foreach (var file in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            count += OperatorFileScope.MetadataTextLength(file);
            if (count > configuration.MaximumTextCharacters)
            {
                throw new OperatorExecutionException("operator.resource.limit", "File metadata exceeds the configured text limit.");
            }

            values.Add(OperatorFileScope.Metadata(file));
        }
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return Valid(ImmutableDictionary<string, OperatorValue>.Empty
            .Add("result", new OperatorList(values.ToImmutable()))
            .Add("total", new OperatorNumber(result.Total)));
    }

    private static int Number(OperatorNodeExecution execution, string name, int fallback, int maximum)
    {
        if (!execution.Inputs.TryGetValue(name, out var input))
        {
            return fallback;
        }
        if (input is not OperatorNumber number || number.Value < 1 || number.Value > maximum
            || number.Value != decimal.Truncate(number.Value))
        {
            throw new OperatorExecutionException("operator.files.page", "File page values must be positive integers within the configured limit.");
        }
        return (int)number.Value;
    }
}

internal static class OperatorFileScope
{
    public static Guid FileId(OperatorNodeExecution execution)
    {
        if (!execution.Inputs.TryGetValue("id", out var value) || value is not OperatorText text
            || !Guid.TryParse(text.Value, out var id) || id == Guid.Empty)
        {
            throw new OperatorExecutionException("operator.files.id", "A valid file ID is required.");
        }
        return id;
    }

    public static long MetadataTextLength(IModuleFiles.FileMetadata file) =>
        file.FileName.Length + (long)file.ContentType.Length + 36;

    public static OperatorObject Metadata(IModuleFiles.FileMetadata file) =>
        new(ImmutableDictionary<string, OperatorValue>.Empty
            .Add("id", new OperatorText(file.Id.ToString("D")))
            .Add("version", new OperatorNumber(file.Version))
            .Add("name", new OperatorText(file.FileName))
            .Add("contentType", new OperatorText(file.ContentType))
            .Add("length", new OperatorNumber(file.Length)));

    public static async Task<Guid> Parent(
        OperatorNodeExecution execution, bool graphFiles, IOperatorContext context, CancellationToken cancellationToken)
    {
        var scope = execution.ScopeIdentity.Match(
            () => throw new OperatorExecutionException("operator.files.scope", "A trusted execution scope is required."),
            value => value);
        var parent = graphFiles ? scope.GraphId.Key : scope.RootRunId.Key;
        var exists = graphFiles
            ? await context.InDeletionState(context.OperatorGraphs, DeletionState.Active)
                .OfVersion(scope.GraphId).AnyAsync(cancellationToken)
            : await context.InDeletionState(context.OperatorRuns, DeletionState.Active)
                .OfKey(scope.RootRunId.Key).AnyAsync(cancellationToken);
        if (parent == Guid.Empty || !exists)
        {
            throw new OperatorExecutionException("operator.files.unavailable", "The file parent is unavailable.");
        }
        return parent;
    }
}
