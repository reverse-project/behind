using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Behind.Common;
using Behind.Operator.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Domain;

public enum OperatorRunStatus
{
    Running,
    Succeeded,
    Degraded,
    Failed,
    Cancelled
}

public enum OperatorNodeStatus
{
    Succeeded,
    Failed,
    Skipped,
    Cancelled
}

public sealed record OperatorDiagnostic(string Code, string Reason, Option<Guid> NodeId);

public sealed record OperatorNodeOutcome(
    Guid NodeId,
    OperatorStage Stage,
    OperatorNodeStatus Status,
    ImmutableDictionary<string, OperatorValue> Outputs,
    Option<OperatorDiagnostic> Diagnostic)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Option<ImmutableDictionary<string, OperatorValue>> Inputs { get; init; }
}

public sealed record OperatorRunScope(Guid RootRunId, ImmutableArray<Guid> InvocationPath);

public sealed record OperatorRun(
    VersionedKey<Guid> Id,
    VersionedKey<Guid> GraphId,
    OperatorRunContext Context,
    OperatorStage Stage,
    OperatorRunStatus Status,
    bool ClassificationEnabled,
    ImmutableArray<OperatorNodeOutcome> Outcomes,
    Option<OperatorClassificationReport> Classification,
    Option<OperatorDiagnostic> Diagnostic)
{
    public ImmutableArray<VersionedKey<Guid>> EntityRevisions { get; init; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Option<ImmutableDictionary<string, OperatorValue>> Inputs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Option<ImmutableDictionary<string, OperatorValue>> Outputs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OperatorRunScope? Scope { get; init; }

    public static Validation<OperatorRun> Start(
        VersionedKey<Guid> id,
        OperatorGraph graph,
        OperatorRunContext context)
    {
        if (id.Key == Guid.Empty || id.Version < 0 || graph.Id.Key == Guid.Empty || graph.Id.Version < 0)
        {
            return Invalid<OperatorRun>(Error("operator.run.invalidIdentity"));
        }

        if (context.IdentityId == Guid.Empty || string.IsNullOrWhiteSpace(context.CorrelationId)
            || !Enum.IsDefined(context.Trigger))
        {
            return Invalid<OperatorRun>(Error("operator.run.invalidContext"));
        }

        return new OperatorRun(
            id, graph.Id, context with { Clock = context.Clock.ToUniversalTime() },
            OperatorStage.Resolution, OperatorRunStatus.Running,
            graph.Classification.Match(() => false, _ => true), [], None, None);
    }

    public Validation<OperatorRun> Advance()
    {
        if (Status != OperatorRunStatus.Running)
        {
            return Invalid<OperatorRun>(Error("operator.run.notRunning"));
        }

        return Stage switch
        {
            OperatorStage.Resolution => this with { Stage = OperatorStage.DataCollection },
            OperatorStage.DataCollection => this with { Stage = OperatorStage.Execution },
            OperatorStage.Execution when ClassificationEnabled => this with { Stage = OperatorStage.Classification },
            _ => Invalid<OperatorRun>(Error("operator.run.noNextStage"))
        };
    }

    public Validation<OperatorRun> Record(OperatorNodeOutcome outcome)
    {
        if (Status != OperatorRunStatus.Running || outcome.Stage != Stage || outcome.NodeId == Guid.Empty
            || !Enum.IsDefined(outcome.Status) || Outcomes.Any(existing => existing.NodeId == outcome.NodeId))
        {
            return Invalid<OperatorRun>(Error("operator.run.invalidOutcome"));
        }

        if (outcome.Diagnostic.Match(
                () => outcome.Status != OperatorNodeStatus.Succeeded,
                diagnostic => outcome.Status == OperatorNodeStatus.Succeeded
                    || string.IsNullOrWhiteSpace(diagnostic.Code) || string.IsNullOrWhiteSpace(diagnostic.Reason))
            || (outcome.Status != OperatorNodeStatus.Succeeded && outcome.Outputs.Count > 0))
        {
            return Invalid<OperatorRun>(Error("operator.run.invalidDiagnosticOrOutputs"));
        }

        return this with { Outcomes = Outcomes.Add(outcome) };
    }

    public Validation<OperatorRun> Complete(Option<OperatorClassificationReport> classification)
    {
        var finalStage = ClassificationEnabled ? OperatorStage.Classification : OperatorStage.Execution;
        if (Status != OperatorRunStatus.Running || Stage != finalStage
            || ClassificationEnabled != classification.Match(() => false, _ => true)
            || classification.Match(() => false, report => !report.IsValid))
        {
            return Invalid<OperatorRun>(Error("operator.run.cannotComplete"));
        }

        var status = OperatorRunStatus.Succeeded;
        if (Outcomes.Any(outcome => outcome.Status == OperatorNodeStatus.Cancelled))
        {
            status = OperatorRunStatus.Cancelled;
        }
        else if (Outcomes.Any(outcome => outcome.Status != OperatorNodeStatus.Succeeded))
        {
            status = OperatorRunStatus.Degraded;
        }

        return this with { Status = status, Classification = classification };
    }

    public Validation<OperatorRun> Terminate(OperatorRunStatus status, OperatorDiagnostic diagnostic)
    {
        if (Status != OperatorRunStatus.Running || status is not (OperatorRunStatus.Failed or OperatorRunStatus.Cancelled)
            || string.IsNullOrWhiteSpace(diagnostic.Code) || string.IsNullOrWhiteSpace(diagnostic.Reason))
        {
            return Invalid<OperatorRun>(Error("operator.run.invalidTermination"));
        }

        return this with { Status = status, Diagnostic = diagnostic };
    }
}
