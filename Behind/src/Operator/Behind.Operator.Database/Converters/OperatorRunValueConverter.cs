using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Behind.Operator.Database.Converters;

public sealed class OperatorRunValueConverter() : ValueConverter<OperatorRun, string>(
    value => Serialize(value), json => Deserialize(json))
{
    public static ValueComparer<OperatorRun> Comparer { get; } = new(
        (left, right) => Serialize(left!) == Serialize(right!),
        value => Serialize(value).GetHashCode(),
        value => Deserialize(Serialize(value)));

    public static string Serialize(OperatorRun value) =>
        TypeDescriptor.GetConverter(typeof(OperatorRunRecord)).ConvertToInvariantString(new OperatorRunRecord(value))
        ?? throw new InvalidOperationException("A persisted run is required.");

    public static OperatorRun Deserialize(string json) =>
        ((OperatorRunRecord)(TypeDescriptor.GetConverter(typeof(OperatorRunRecord)).ConvertFromInvariantString(json)
            ?? throw new InvalidOperationException("A persisted run is required."))).State;
}

public sealed class OperatorRunRecordTypeConverter : TypeConverter
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new OperatorRunRecordJsonConverterFactory());
        return options;
    }

    public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) =>
        sourceType == typeof(string) || base.CanConvertFrom(context, sourceType);

    public override bool CanConvertTo(ITypeDescriptorContext? context, Type? destinationType) =>
        destinationType == typeof(string) || base.CanConvertTo(context, destinationType);

    public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) =>
        value is string json
            ? JsonSerializer.Deserialize<OperatorRunRecord>(json, Options)
                ?? throw new JsonException("A persisted run is required.")
            : base.ConvertFrom(context, culture, value);

    public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType) =>
        destinationType == typeof(string) && value is OperatorRunRecord record
            ? JsonSerializer.Serialize(record, Options)
            : base.ConvertTo(context, culture, value, destinationType);
}

public sealed class OperatorRunRecordJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert == typeof(OperatorRunRecord);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) => new Converter();

    private sealed class Converter : JsonConverter<OperatorRunRecord>
    {
        private static readonly JsonSerializerOptions StateOptions = CreateStateOptions();

        private static JsonSerializerOptions CreateStateOptions()
        {
            var options = OperatorGraphDocumentJsonConverterFactory.CreateOptions();
            options.RespectRequiredConstructorParameters = true;
            options.RespectNullableAnnotations = true;
            return options;
        }

        public override OperatorRunRecord Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(JsonSerializer.Deserialize<OperatorRun>(ref reader, StateOptions)
                ?? throw new JsonException("A persisted run is required."));

        public override void Write(Utf8JsonWriter writer, OperatorRunRecord value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.State, StateOptions);
    }
}
