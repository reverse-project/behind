using System.ComponentModel;
using System.Globalization;
using Behind.Common;

namespace Behind.Common.Scheduling;

public sealed class CronExpressionTypeConverter : TypeConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType) =>
        destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) =>
        value is string text
            ? CronExpression.Parse(text.ToOption()).Match(
                errors => throw new FormatException(string.Join(
                    "; ", errors.Select(error => error.Message.GetOrElse(string.Empty)))),
                expression => expression)
            : base.ConvertFrom(context, culture, value);

    public override object? ConvertTo(
        ITypeDescriptorContext? context,
        CultureInfo? culture,
        object? value,
        Type destinationType) =>
        destinationType == typeof(string) && value is CronExpression expression
            ? expression.Text
            : base.ConvertTo(context, culture, value, destinationType);
}
