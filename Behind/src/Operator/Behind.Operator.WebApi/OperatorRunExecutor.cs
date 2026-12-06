using System.Collections.Immutable;
using System.Data;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi;

internal sealed record OperatorRunExecution(Option<OperatorExecutionResult> Result, Option<string> Error);

internal sealed record OperatorRunUploadFile(string FileName, string ContentType, byte[] Content);

internal sealed record OperatorRunUpload(
    IModuleFiles Files, ImmutableArray<OperatorRunUploadFile> Items, string InputName);

internal static class OperatorRunExecutor
{
    public static Task<OperatorRunExecution> Execute(
        OperatorRun started,
        OperatorGraphDocument document,
        ImmutableDictionary<string, OperatorValue> inputs,
        ImmutableArray<IOperatorNodeExecutor> executors,
        IOperatorExecutionAuthorization authorization,
        OperatorRunCommands commands,
        IOperatorContext context,
        ILogger<OperatorExecutionEngine> logger,
        CancellationToken cancellationToken) =>
        ExecuteCore(started, document, inputs, executors, authorization, commands, context, logger, None, cancellationToken);

    public static Task<OperatorRunExecution> ExecuteWithUpload(
        OperatorRun started,
        OperatorGraphDocument document,
        ImmutableDictionary<string, OperatorValue> inputs,
        ImmutableArray<IOperatorNodeExecutor> executors,
        IOperatorExecutionAuthorization authorization,
        OperatorRunCommands commands,
        IOperatorContext context,
        ILogger<OperatorExecutionEngine> logger,
        OperatorRunUpload upload,
        CancellationToken cancellationToken) =>
        ExecuteCore(started, document, inputs, executors, authorization, commands, context, logger, Some(upload), cancellationToken);

    private static async Task<OperatorRunExecution> ExecuteCore(
        OperatorRun started,
        OperatorGraphDocument document,
        ImmutableDictionary<string, OperatorValue> inputs,
        ImmutableArray<IOperatorNodeExecutor> executors,
        IOperatorExecutionAuthorization authorization,
        OperatorRunCommands commands,
        IOperatorContext context,
        ILogger<OperatorExecutionEngine> logger,
        Option<OperatorRunUpload> upload,
        CancellationToken cancellationToken)
    {
        try
        {
            if (context.Context.Database.CurrentTransaction is not null)
            {
                return Failure("operator.execution.initialPersistence.failed");
            }
            if (upload.Match(() => false, _ => true))
            {
                var attachment = upload.Match(() => throw new InvalidOperationException(), value => value);
                var ports = document.Graph.Inputs.Where(port => port.Name == attachment.InputName).ToArray();
                if (started.GraphId != document.Graph.Id || ports.Length != 1
                    || ports[0].Type != OperatorDataType.TextList || inputs.ContainsKey(attachment.InputName)
                    || attachment.Items.IsDefaultOrEmpty)
                {
                    return Failure("operator.execution.inputs.invalid");
                }
                await using var transaction = await context.Context.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable, cancellationToken);
                var committed = false;
                try
                {
                    if (!await context.InDeletionState(context.OperatorGraphs, DeletionState.Active)
                        .OfVersion(started.GraphId).AnyAsync(cancellationToken))
                    {
                        return Failure("operator.execution.initialPersistence.failed");
                    }
                    var ids = ImmutableArray.CreateBuilder<Guid>(attachment.Items.Length);
                    foreach (var item in attachment.Items)
                    {
                        ids.Add(await attachment.Files.Add(new IModuleFiles.Upload(
                            OperatorFileTypes.RunFiles, item.FileName, item.ContentType, item.Content),
                            cancellationToken));
                    }
                    await attachment.Files.Attach(OperatorFileTypes.RunFiles, started.Id.Key, ids.ToImmutable(), cancellationToken);
                    foreach (var id in ids)
                    {
                        if ((await attachment.Files.GetScoped(
                            OperatorFileTypes.RunFiles, started.Id.Key, id, cancellationToken)).IsNone())
                        {
                            return Failure("operator.execution.initialPersistence.failed");
                        }
                    }
                    inputs = inputs.Add(attachment.InputName,
                        new OperatorTextList(ids.Select(id => id.ToString("D")).ToImmutableArray()));
                    started = started with { Inputs = inputs };
                    if (await commands.Save(started, 0, cancellationToken) is not VersionedSaveResult.Saved)
                    {
                        return Failure("operator.execution.initialPersistence.failed");
                    }
                    await transaction.CommitAsync(cancellationToken);
                    committed = true;
                }
                finally
                {
                    if (!committed)
                    {
                        context.Context.ChangeTracker.Clear();
                    }
                }
            }
            else
            {
                started = started with { Inputs = inputs };
                if (await commands.Save(started, 0, cancellationToken) is not VersionedSaveResult.Saved)
                {
                    return Failure("operator.execution.initialPersistence.failed");
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            logger.LogError("Operator run {RunId} initial persistence failed", started.Id.Key);
            return Failure("operator.execution.initialPersistence.failed");
        }

        OperatorExecutionResult result;
        var unexpectedFailure = false;
        try
        {
            var execution = await new OperatorExecutionEngine(executors, authorization, logger)
                .ExecuteAsync(started.Id, document.Graph, document.ChildGraphs, started.Context,
                    inputs, OperatorHost.Web, cancellationToken, started.EntityRevisions);
            result = execution.Match(
                _ => throw new InvalidOperationException("The execution engine rejected a valid run request."),
                value => value);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            result = Terminal(started, OperatorRunStatus.Cancelled, "operator.cancelled");
        }
        catch (Exception)
        {
            logger.LogError("Operator run {RunId} encountered an unexpected execution failure", started.Id.Key);
            unexpectedFailure = true;
            result = Terminal(started, OperatorRunStatus.Failed, "operator.execution.unexpected");
        }

        try
        {
            if (!await Persist(result, started, commands, context, CancellationToken.None))
            {
                return Failure("operator.execution.terminalPersistence.failed");
            }
        }
        catch (Exception)
        {
            logger.LogError("Operator run {RunId} terminal persistence failed; its initial revision remains", started.Id.Key);
            return Failure("operator.execution.terminalPersistence.failed");
        }

        return unexpectedFailure
            ? Failure("operator.execution.unexpected")
            : new OperatorRunExecution(Some(result), None);
    }

    private static OperatorRunExecution Failure(string code) => new(None, Some(code));

    private static OperatorExecutionResult Terminal(OperatorRun initialRun, OperatorRunStatus status, string code)
    {
        var terminal = initialRun.Terminate(status, new OperatorDiagnostic(code, "Execution did not complete.", None))
            .Match(_ => throw new InvalidOperationException("Cannot terminate the initial run."), value => value);
        return new OperatorExecutionResult(
            new OperatorScopeExecution([], terminal, ImmutableDictionary<string, OperatorValue>.Empty), []);
    }

    private static async Task<bool> Persist(
        OperatorExecutionResult execution,
        OperatorRun started,
        OperatorRunCommands commands,
        IOperatorContext context,
        CancellationToken cancellationToken)
    {
        if (execution.Run.Id != started.Id || execution.Run.GraphId != started.GraphId)
        {
            return false;
        }

        await using var transaction = await context.Context.Database.BeginTransactionAsync(cancellationToken);
        foreach (var child in execution.Children)
        {
            var initialChild = child.Run with { Id = new VersionedKey<Guid>(child.Run.Id.Key, 1) };
            if (await commands.Save(initialChild, 0, cancellationToken) is not VersionedSaveResult.Saved)
            {
                await transaction.RollbackAsync(cancellationToken);
                return false;
            }
        }

        var completed = execution.Run with { Id = new VersionedKey<Guid>(started.Id.Key, 2) };
        if (await commands.Save(completed, 1, cancellationToken) is not VersionedSaveResult.Saved)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }
}
