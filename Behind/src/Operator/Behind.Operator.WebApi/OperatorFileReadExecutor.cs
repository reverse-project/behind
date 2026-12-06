using System.Collections.Immutable;
using System.Data;
using System.Text;
using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Common.Storage;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi;

internal sealed class OperatorFileReadExecutor(
    bool graphFiles, OperatorStage stage, IOperatorContext context, IModuleFiles files,
    OperatorBuiltInNodeConfiguration configuration, bool readText = false) : IOperatorNodeExecutor
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public OperatorCapability Capability { get; } = new(
        new OperatorCapabilityReference(
            $"operator.files.read-{(readText ? "text-" : "")}{(graphFiles ? "graph" : "job")}{(stage == OperatorStage.Execution ? ".execution" : "")}",
            new Version(1, 0, 0)),
        $"operator.files.read-{(readText ? "text-" : "")}{(graphFiles ? "graph" : "job")}",
        stage == OperatorStage.DataCollection ? OperatorNodeKind.Query : OperatorNodeKind.Transformer, stage,
        [new OperatorPort("id", OperatorDataType.Text, true)],
        [new OperatorPort("result", OperatorDataType.Text, true),
            new OperatorPort("contentType", OperatorDataType.Text, true)],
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
        IModuleFiles.FileContent content;
        try
        {
            content = (await files.OpenScoped(graphFiles ? OperatorFileListExecutor.GraphFileType : OperatorFileListExecutor.RunFileType,
                    parent, id, readText ? configuration.MaximumTextCharacters : configuration.MaximumTextCharacters / 4 * 3,
                    cancellationToken))
                .Match(() => throw new OperatorExecutionException("operator.files.unavailable", "The file is unavailable."),
                    result => result);
        }
        catch (ContentSizeLimitExceededException)
        {
            throw new OperatorExecutionException("operator.resource.limit", "File content exceeds the configured text limit.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        string result;
        if (readText)
        {
            try
            {
                var bytes = content.Bytes.AsSpan();
                if (bytes.StartsWith("\uFEFF"u8))
                {
                    bytes = bytes[3..];
                }
                result = StrictUtf8.GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                throw new OperatorExecutionException("operator.files.encoding", "The file is not valid UTF-8 text.");
            }
        }
        else
        {
            result = Convert.ToBase64String(content.Bytes);
        }
        cancellationToken.ThrowIfCancellationRequested();
        if ((long)result.Length + content.ContentType.Length > configuration.MaximumTextCharacters)
        {
            throw new OperatorExecutionException("operator.resource.limit", "File content exceeds the configured text limit.");
        }
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return Valid(ImmutableDictionary<string, OperatorValue>.Empty
            .Add("result", new OperatorText(result))
            .Add("contentType", new OperatorText(content.ContentType)));
    }
}
