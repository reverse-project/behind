using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Behind.Common;
using Behind.Operator.Common;

namespace Behind.Operator.Domain;

public abstract record OperatorInput;

public sealed record OperatorLiteralInput(OperatorValue Value) : OperatorInput;

public sealed record OperatorFixtureInput(Guid FixtureId) : OperatorInput;

public sealed record OperatorOutputInput(Guid NodeId, string Port) : OperatorInput;

public sealed record OperatorGraphInput(string Port) : OperatorInput;

public sealed record OperatorGraphOutput(string Name, OperatorDataType Type, OperatorInput Value);

public abstract record OperatorGraphEntity;

public sealed record OperatorFixtureEntity(Guid FixtureId) : OperatorGraphEntity;

public sealed record OperatorNodeEntity(Guid NodeId) : OperatorGraphEntity;

public sealed record OperatorNodeInputEntity(Guid NodeId, string Port) : OperatorGraphEntity;

public sealed record OperatorNodeOutputEntity(Guid NodeId, string Port) : OperatorGraphEntity;

public sealed record OperatorGraphInputEntity(string Port) : OperatorGraphEntity;

public sealed record OperatorGraphOutputEntity(string Port) : OperatorGraphEntity;

public sealed record OperatorEntityReference(
    ImmutableArray<Guid> InvocationPath,
    OperatorGraphEntity Entity);

public sealed record OperatorEntityInput(OperatorEntityReference Reference) : OperatorInput;

public sealed record OperatorNodeReuse(
    Guid Id,
    string Name,
    OperatorEntityReference Definition,
    ImmutableDictionary<string, OperatorInput> Inputs,
    Option<OperatorErrorPolicy> ErrorPolicy);

public sealed record OperatorSubgraphInvocation(
    Guid Id,
    string Name,
    VersionedKey<Guid> ChildGraphId,
    ImmutableDictionary<string, OperatorInput> Inputs,
    ImmutableDictionary<string, string> OutputMappings,
    Option<OperatorErrorPolicy> ErrorPolicy)
{
    public OperatorErrorPolicy EffectiveErrorPolicy(OperatorErrorPolicy graphPolicy) =>
        ErrorPolicy.Match(() => graphPolicy, policy => policy);
}

public sealed record OperatorFixture(Guid Id, string Name, OperatorValue Value);

public sealed record OperatorNode(
    Guid Id,
    string Name,
    OperatorCapabilityReference Capability,
    ImmutableDictionary<string, OperatorInput> Inputs,
    Option<OperatorErrorPolicy> ErrorPolicy)
{
    public OperatorErrorPolicy EffectiveErrorPolicy(OperatorErrorPolicy graphPolicy) =>
        ErrorPolicy.Match(() => graphPolicy, policy => policy);
}

public sealed record OperatorDependency(Guid Source, Guid Target);

public sealed record OperatorTrigger(
    Guid Id,
    OperatorTriggerKind Kind,
    ImmutableDictionary<string, OperatorValue> Parameters);

public sealed record OperatorCanvasPosition(int X, int Y);

public sealed record OperatorGraph(
    VersionedKey<Guid> Id,
    string Name,
    ImmutableArray<OperatorNode> Nodes,
    ImmutableArray<OperatorDependency> Dependencies,
    ImmutableArray<OperatorFixture> Fixtures,
    ImmutableArray<OperatorTrigger> Triggers,
    OperatorErrorPolicy ErrorPolicy,
    Option<OperatorClassification> Classification)
{
    public ImmutableArray<OperatorPort> Inputs { get; init; } = [];

    public ImmutableArray<OperatorGraphOutput> Outputs { get; init; } = [];

    public ImmutableArray<OperatorSubgraphInvocation> Subgraphs { get; init; } = [];

    public ImmutableArray<OperatorNodeReuse> ReusedNodes { get; init; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableDictionary<string, OperatorCanvasPosition>? Layout { get; init; }
}

public sealed record OperatorPlannedNode(OperatorNode Node, OperatorCapability Capability);

public abstract record OperatorPlanStep(Guid Id, OperatorStage StartStage, OperatorStage EndStage);

public sealed record OperatorNodeStep(OperatorPlannedNode PlannedNode)
    : OperatorPlanStep(PlannedNode.Node.Id, PlannedNode.Capability.Stage, PlannedNode.Capability.Stage);

public sealed record OperatorSubgraphStep(
    OperatorSubgraphInvocation Invocation,
    OperatorExecutionPlan ChildPlan,
    OperatorStage Start,
    OperatorStage End)
    : OperatorPlanStep(Invocation.Id, Start, End);

public sealed record OperatorPlanDependency(OperatorNodeAddress Source, OperatorNodeAddress Target, bool Required = true);

public abstract record OperatorValueSource;

public sealed record OperatorConstantSource(OperatorValue Value) : OperatorValueSource;

public sealed record OperatorParameterSource(string Port, OperatorDataType Type) : OperatorValueSource;

public sealed record OperatorOutputSource(OperatorNodeAddress Address, string Port) : OperatorValueSource;

public sealed record OperatorNodeBindings(
    OperatorNodeAddress Address,
    ImmutableDictionary<string, OperatorValueSource> Inputs);

public sealed record OperatorClassificationBindings(
    OperatorValueSource Expected,
    OperatorValueSource Observed);

public sealed record OperatorScopeBindings(
    ImmutableArray<Guid> InvocationPath,
    OperatorExecutionPlan Plan,
    Option<OperatorSubgraphInvocation> Invocation,
    ImmutableDictionary<string, OperatorValueSource> Outputs,
    Option<OperatorClassificationBindings> Classification);

public sealed record OperatorExecutionPlan(
    OperatorGraph Graph,
    ImmutableArray<OperatorPlannedNode> Nodes)
{
    public ImmutableArray<OperatorPlanStep> Steps { get; init; } =
        Nodes.Select(node => (OperatorPlanStep)new OperatorNodeStep(node)).ToImmutableArray();

    public ImmutableArray<OperatorNodeAddress> ExecutionOrder { get; init; } = [];

    public ImmutableArray<OperatorPlanDependency> Dependencies { get; init; } = [];

    public ImmutableArray<OperatorNodeBindings> Bindings { get; init; } = [];

    public ImmutableArray<OperatorScopeBindings> Scopes { get; init; } = [];
}
