using System.Collections.Immutable;
using Behind.Common;

namespace Behind.Operator.Common;

public abstract record OperatorValue
{
    public abstract OperatorDataType Type { get; }
}

public sealed record OperatorText([property: Sensible] string Value) : OperatorValue
{
    public override OperatorDataType Type => OperatorDataType.Text;
}

public sealed record OperatorTextList([property: Sensible] ImmutableArray<string> Values) : OperatorValue
{
    public override OperatorDataType Type => OperatorDataType.TextList;
}

public sealed record OperatorSecretReference(string Provider, [property: Sensible] string Key) : OperatorValue
{
    public override OperatorDataType Type => OperatorDataType.Secret;

    public override string ToString() => nameof(OperatorSecretReference);
}

public sealed record OperatorNumber(decimal Value) : OperatorValue
{
    public override OperatorDataType Type => OperatorDataType.Number;
}

public sealed record OperatorBoolean(bool Value) : OperatorValue
{
    public override OperatorDataType Type => OperatorDataType.Boolean;
}

public sealed record OperatorDate(DateOnly Value) : OperatorValue
{
    public override OperatorDataType Type => OperatorDataType.Date;
}

public sealed record OperatorTime(TimeOnly Value) : OperatorValue
{
    public override OperatorDataType Type => OperatorDataType.Time;
}

public sealed record OperatorDateTime(DateTimeOffset Value) : OperatorValue
{
    public override OperatorDataType Type => OperatorDataType.DateTime;
}

public sealed record OperatorList([property: Sensible] ImmutableArray<OperatorValue> Values) : OperatorValue
{
    public override OperatorDataType Type => OperatorDataType.List;
}

public sealed record OperatorObject([property: Sensible] ImmutableDictionary<string, OperatorValue> Values) : OperatorValue
{
    public override OperatorDataType Type => OperatorDataType.Object;
}
