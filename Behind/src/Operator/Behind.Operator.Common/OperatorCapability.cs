using System.Collections.Immutable;

namespace Behind.Operator.Common;

public enum OperatorStage
{
    Resolution,
    DataCollection,
    Execution,
    Classification
}

public enum OperatorNodeKind
{
    Ignore,
    Filter,
    Transformer,
    Generator,
    Query,
    EntityOperation,
    Integration,
    ClassificationRule
}

public enum OperatorDataType
{
    Text,
    TextList,
    Secret,
    Number,
    Boolean,
    Date,
    Time,
    DateTime,
    List,
    Object
}

public enum OperatorHost
{
    Web,
    Console
}

public enum OperatorRetrySafety
{
    Never,
    Idempotent,
    RequiresIdempotencyKey
}

public sealed record OperatorCapabilityReference(string Key, Version Version);

public sealed record OperatorPort(string Name, OperatorDataType Type, bool Required);

public sealed record OperatorCapability(
    OperatorCapabilityReference Reference,
    string NameKey,
    OperatorNodeKind Kind,
    OperatorStage Stage,
    ImmutableArray<OperatorPort> Inputs,
    ImmutableArray<OperatorPort> Outputs,
    ImmutableHashSet<OperatorHost> Hosts,
    ImmutableArray<string> RequiredPermissions,
    bool HasSideEffects,
    OperatorRetrySafety RetrySafety);
