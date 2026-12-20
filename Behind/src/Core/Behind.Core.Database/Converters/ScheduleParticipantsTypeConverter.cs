using System.ComponentModel;
using System.Globalization;
using Behind.Common;
using Behind.Core.Database.Converters;
using Behind.Core.Database.DataTransferObjects;

namespace Behind.Core.Database.Converters;

public sealed class ScheduleParticipantsTypeConverter : TypeConverter
{
    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType) =>
        destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) =>
        value is string json
            ? ScheduleParticipantsExtensions.ParseScheduleParticipants(json.ToOption())
            : base.ConvertFrom(context, culture, value);

    public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType) =>
        destinationType == typeof(string) && value is ScheduleParticipants participants
            ? participants.ToJson()
            : base.ConvertTo(context, culture, value, destinationType);
}
