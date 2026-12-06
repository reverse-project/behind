using System.Collections.Immutable;
using System.Text.Json;

namespace Behind.Operator.Snowflake;

public sealed record SnowflakeQueryResult(
    ImmutableArray<string> Columns,
    ImmutableArray<ImmutableArray<JsonElement>> Rows);
