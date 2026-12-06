using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Behind.Common;
using Behind.Operator.Common;

namespace Behind.Operator.Domain;

public enum OperatorDatasetOperation
{
    Read,
    Write
}

public sealed record OperatorMappedNode(
    Guid Id,
    Guid EntityId,
    ImmutableDictionary<string, OperatorInput> Inputs,
    Option<OperatorErrorPolicy> ErrorPolicy)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OperatorDatasetOperation? DatasetOperation { get; init; }
}

public sealed record OperatorMappedFixture(Guid Id, Guid EntityId);

public sealed record OperatorMappedInput(Guid EntityId, string Name);

public sealed record OperatorMappedOutput(Guid EntityId, string Name, OperatorInput Value);

public sealed record OperatorMappedTrigger(Guid Id, Guid EntityId);

public sealed record OperatorGraphMap(
    VersionedKey<Guid> Id,
    string Name,
    ImmutableArray<OperatorMappedNode> Nodes,
    ImmutableArray<OperatorMappedFixture> Fixtures,
    ImmutableArray<OperatorMappedInput> Inputs,
    ImmutableArray<OperatorMappedOutput> Outputs,
    ImmutableArray<OperatorMappedTrigger> Triggers,
    ImmutableArray<OperatorDependency> Dependencies,
    ImmutableArray<OperatorSubgraphInvocation> Subgraphs,
    OperatorErrorPolicy ErrorPolicy,
    Option<OperatorClassification> Classification)
{
    public ImmutableDictionary<string, OperatorCanvasPosition> Layout { get; init; }
        = ImmutableDictionary<string, OperatorCanvasPosition>.Empty;
}
