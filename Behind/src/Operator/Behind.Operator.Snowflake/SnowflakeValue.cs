using System.Data;

namespace Behind.Operator.Snowflake;

public sealed record SnowflakeValue
{
    private SnowflakeValue(DbType type, object value)
    {
        Type = type;
        Value = value;
    }

    internal DbType Type { get; }
    internal object Value { get; }

    public static SnowflakeValue Text(string value, int maximumLength)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (maximumLength < 1 || value.Length > maximumLength)
        {
            throw new ArgumentException("Parameter exceeds the size limit.", nameof(value));
        }

        return new(DbType.String, value);
    }

    public static SnowflakeValue Integer(long value) => new(DbType.Int64, value);
    public static SnowflakeValue Number(decimal value) => new(DbType.Decimal, value);
    public static SnowflakeValue Boolean(bool value) => new(DbType.Boolean, value);
    public static SnowflakeValue Date(DateOnly value) => new(DbType.Date, value.ToDateTime(TimeOnly.MinValue));
    public static SnowflakeValue Time(TimeOnly value) =>
        new(DbType.Time, System.DateTime.MinValue.Add(value.ToTimeSpan()));
    public static SnowflakeValue DateTime(DateTimeOffset value) => new(DbType.DateTimeOffset, value);
    public static SnowflakeValue Null() => new(DbType.String, DBNull.Value);
    public override string ToString() => "SnowflakeValue { [REDACTED] }";
}
