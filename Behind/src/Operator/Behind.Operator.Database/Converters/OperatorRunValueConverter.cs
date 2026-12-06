using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Behind.Common;
using Behind.Operator.Domain;

namespace Behind.Operator.Database.Converters;

public static class OperatorRunValueConverter
{
    public static string Serialize(OperatorRun value) =>
        TypeDescriptor.GetConverter(typeof(OperatorRunSerialization)).ConvertToInvariantString(new OperatorRunSerialization(value))
        ?? throw new InvalidOperationException("A persisted run is required.");

    public static OperatorRun Deserialize(string json) =>
        ((OperatorRunSerialization)(TypeDescriptor.GetConverter(typeof(OperatorRunSerialization)).ConvertFromInvariantString(json)
            ?? throw new InvalidOperationException("A persisted run is required."))).State;
}

[TypeConverter(typeof(OperatorRunRecordTypeConverter))]
public sealed record OperatorRunSerialization([property: Sensible] OperatorRun State)
{
    public override string ToString() => nameof(OperatorRunSerialization);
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
            ? JsonSerializer.Deserialize<OperatorRunSerialization>(json, Options)
                ?? throw new JsonException("A persisted run is required.")
            : base.ConvertFrom(context, culture, value);

    public override object? ConvertTo(ITypeDescriptorContext? context, CultureInfo? culture, object? value, Type destinationType) =>
        destinationType == typeof(string) && value is OperatorRunSerialization record
            ? JsonSerializer.Serialize(record, Options)
            : base.ConvertTo(context, culture, value, destinationType);
}

public sealed class OperatorRunRecordJsonConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert == typeof(OperatorRunSerialization);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) => new Converter();

    private sealed class Converter : JsonConverter<OperatorRunSerialization>
    {
        private static readonly JsonSerializerOptions StateOptions = CreateStateOptions();

        private static JsonSerializerOptions CreateStateOptions()
        {
            var options = OperatorGraphDocumentJsonConverterFactory.CreateOptions();
            options.RespectRequiredConstructorParameters = true;
            options.RespectNullableAnnotations = true;
            return options;
        }

        public override OperatorRunSerialization Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(JsonSerializer.Deserialize<OperatorRun>(ref reader, StateOptions)
                ?? throw new JsonException("A persisted run is required."));

        public override void Write(Utf8JsonWriter writer, OperatorRunSerialization value, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, value.State, StateOptions);
    }
}
