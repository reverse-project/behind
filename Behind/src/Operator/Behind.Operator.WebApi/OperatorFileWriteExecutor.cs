using System.Collections.Immutable;
using System.Data;
using System.Text;
using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Net.Http.Headers;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi;

internal sealed class OperatorFileWriteExecutor(
    bool graphFiles, bool writeText, IOperatorContext context, IModuleFiles files,
    OperatorBuiltInNodeConfiguration configuration) : IOperatorNodeExecutor
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public OperatorCapability Capability { get; } = new(
        new OperatorCapabilityReference(
            $"operator.files.write-{(writeText ? "text-" : "")}{(graphFiles ? "graph" : "job")}",
            new Version(1, 0, 0)),
        $"operator.files.write-{(writeText ? "text-" : "")}{(graphFiles ? "graph" : "job")}",
        OperatorNodeKind.EntityOperation, OperatorStage.Execution,
        [new OperatorPort("name", OperatorDataType.Text, true),
            new OperatorPort("contentType", OperatorDataType.Text, true),
            new OperatorPort("value", OperatorDataType.Text, true)],
        [new OperatorPort("result", OperatorDataType.Text, true)],
        ImmutableHashSet.Create(OperatorHost.Web), [OperatorModule.ReadGrant, OperatorModule.WriteGrant],
        true, OperatorRetrySafety.Never);

    public async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var name = Text(execution, "name");
        var suppliedType = Text(execution, "contentType");
        var value = Text(execution, "value");
        if ((long)name.Length + suppliedType.Length + value.Length > configuration.MaximumTextCharacters
            || configuration.MaximumTextCharacters < 36)
        {
            throw new OperatorExecutionException("operator.resource.limit", "File input exceeds the configured text limit.");
        }
        if (!MediaTypeHeaderValue.TryParse(suppliedType, out var parsed)
            || parsed.MediaType.Value is not { Length: > 0 } contentType
            || contentType.Length > IModuleFiles.MaxContentTypeLength)
        {
            throw new OperatorExecutionException("operator.files.content-type", "A valid file content type is required.");
        }

        var fileName = name.ToSafeFileName("file", IModuleFiles.MaxFileNameLength);
        byte[] content;
        try
        {
            _ = StrictUtf8.GetByteCount(fileName);
            if (writeText)
            {
                if (StrictUtf8.GetByteCount(value) > configuration.MaximumTextCharacters)
                {
                    throw new OperatorExecutionException("operator.resource.limit", "File content exceeds the configured text limit.");
                }
                content = StrictUtf8.GetBytes(value);
            }
            else
            {
                content = Convert.FromBase64String(value);
                if (content.Length > configuration.MaximumTextCharacters / 4L * 3)
                {
                    throw new OperatorExecutionException("operator.resource.limit", "File content exceeds the configured text limit.");
                }
            }
        }
        catch (FormatException)
        {
            throw new OperatorExecutionException("operator.files.encoding", "File content must be valid base64.");
        }
        catch (EncoderFallbackException)
        {
            throw new OperatorExecutionException("operator.files.encoding", "File name and text content must be valid UTF-8.");
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (context.Context.Database.CurrentTransaction is { } current
            && current.GetDbTransaction().IsolationLevel != IsolationLevel.Serializable)
        {
            throw new InvalidOperationException("Operator file writes require a serializable transaction.");
        }
        await using var transaction = context.Context.Database.CurrentTransaction is null
            ? await context.Context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken)
            : null;
        var parent = await OperatorFileScope.Parent(execution, graphFiles, context, cancellationToken);
        var type = graphFiles ? OperatorFileListExecutor.GraphFileType : OperatorFileListExecutor.RunFileType;
        var id = await files.Add(new IModuleFiles.Upload(
            type, fileName, contentType, content), cancellationToken);
        await files.Attach(type, parent, [id], cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }
        return Valid(ImmutableDictionary<string, OperatorValue>.Empty.Add("result", new OperatorText(id.ToString("D"))));
    }

    private static string Text(OperatorNodeExecution execution, string name) =>
        execution.Inputs.TryGetValue(name, out var value) && value is OperatorText { Value: not null } text
            ? text.Value
            : throw new OperatorExecutionException("operator.input.invalid", $"Input '{name}' must be text.");
}
