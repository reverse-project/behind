using System.Collections.Immutable;
using Behind.Common;

namespace Behind.Operator.Common;

public enum OperatorErrorPolicy
{
    Stop,
    Skip
}

public enum OperatorTriggerKind
{
    Manual,
    ApplicationEvent,
    Schedule,
    Kubernetes,
    DockerCompose,
    PodmanCompose
}

public sealed record OperatorRunContext(
    Guid IdentityId,
    OperatorTriggerKind Trigger,
    string CorrelationId,
    DateTimeOffset Clock);

public sealed record OperatorNodeAddress(ImmutableArray<Guid> InvocationPath, Guid NodeId)
{
    public bool Equals(OperatorNodeAddress? other) =>
        other is not null && NodeId == other.NodeId && InvocationPath.SequenceEqual(other.InvocationPath);

    public override int GetHashCode() =>
        InvocationPath.Aggregate(NodeId.GetHashCode(), (hash, id) => HashCode.Combine(hash, id));
}

public sealed record OperatorExecutionNode(Guid Id, string Name, OperatorCapabilityReference Capability);

public sealed record OperatorExecutionScopeIdentity(
    VersionedKey<Guid> GraphId,
    VersionedKey<Guid> RunId,
    VersionedKey<Guid> RootRunId);

public sealed record OperatorNodeExecution(
    OperatorNodeAddress Address,
    OperatorExecutionNode Node,
    OperatorRunContext Context,
    ImmutableDictionary<string, OperatorValue> Inputs,
    string IdempotencyKey)
{
    public Option<OperatorExecutionScopeIdentity> ScopeIdentity { get; init; }
}

public interface IOperatorNodeExecutor
{
    OperatorCapability Capability { get; }

    ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution,
        CancellationToken cancellationToken);
}

public interface IOperatorNodeExecutorAvailability
{
    // Must be fast and side-effect-free; executors must still handle availability changing after this check.
    bool IsAvailable { get; }
}

public interface IOperatorExecutionAuthorization
{
    ValueTask<Validation<ValueTuple>> ValidateAsync(
        OperatorCapability capability,
        OperatorRunContext context,
        CancellationToken cancellationToken);
}

public sealed class OperatorExecutionException(string code, string reason) : Exception(reason)
{
    public string Code { get; } = code;
}
