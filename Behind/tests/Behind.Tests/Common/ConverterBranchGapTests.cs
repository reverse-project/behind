using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Behind.Common.Configuration;
using Behind.Common.Converters;
using Behind.Core.Common.Configuration;
using Behind.Core.Common.Converters;
using Behind.Core.Database.Converters;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Database.Converters;
using Behind.Core.Domain.Converters;

namespace Behind.Tests.Common;

public sealed class ConverterBranchGapTests
{
    [Fact]
    public void SensibleJsonConverterFactory_HandlesDiscoveryReadAndWriteBranches()
    {
        var factory = new SensibleJsonConverterFactory();
        Assert.True(factory.CanConvert(typeof(SensibleSample)));
        Assert.True(factory.CanConvert(typeof(SensibleFieldSample)));
        Assert.False(factory.CanConvert(typeof(OrdinarySample)));

        var options = new JsonSerializerOptions();
        options.Converters.Add(factory);
        var source = """{"Secret":"sensitive-value","Ordinary":"plain","Ignored":"skip"}""";
        var parsed = JsonSerializer.Deserialize<SensibleSample>(source, options);
        Assert.NotNull(parsed);
        Assert.Equal("sensitive-value", parsed.Secret);
        Assert.Equal("plain", parsed.Ordinary);
        Assert.Equal("default", parsed.Ignored);

        using (new SensitiveContext())
        {
            var json = JsonSerializer.Serialize(parsed, options);
            Assert.Contains("se...........ue", json);
            Assert.Contains("\"Ordinary\":\"plain\"", json);
            Assert.Contains("\"Optional\":null", json);
            using var serialized = JsonDocument.Parse(json);
            Assert.False(serialized.RootElement.TryGetProperty("Ignored", out _));

            var fieldJson = JsonSerializer.Serialize(new SensibleFieldSample(), options);
            Assert.Contains("fi.................ue", fieldJson);

            using var document = JsonDocument.Parse("""{"value":1}""");
            var elementConverter = factory.CreateConverter(typeof(JsonElement), options);
            var elementOptions = new JsonSerializerOptions();
            elementOptions.Converters.Add(elementConverter);
            Assert.Equal("""{"value":1}""", JsonSerializer.Serialize(document.RootElement, elementOptions));
        }

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<SensibleSample>("{malformed", options));

        var directConverter = Assert.IsAssignableFrom<JsonConverter<SensibleSample>>(
            factory.CreateConverter(typeof(SensibleSample), options));
        Assert.Throws<JsonException>(() => ReadDirect(directConverter, "null", options));
    }

    [Fact]
    public void OptionJsonConverterFactory_HandlesNullMalformedValuesAndRoundTrips()
    {
        var factory = new OptionJsonConverterFactory();
        Assert.True(factory.CanConvert(typeof(Option<int>)));
        Assert.False(factory.CanConvert(typeof(int)));

        var options = new JsonSerializerOptions();
        options.Converters.Add(factory);

        Assert.True(JsonSerializer.Deserialize<Option<int>>("null", options).IsNone());
        Assert.True(JsonSerializer.Deserialize<Option<int>>("\"  \"", options).IsNone());
        Assert.Equal(Some(42), JsonSerializer.Deserialize<Option<int>>("\"42\"", options));
        Assert.Equal(Some(42), JsonSerializer.Deserialize<Option<int>>("42", options));
        Assert.Equal("null", JsonSerializer.Serialize((Option<int>)None, options));
        Assert.Equal("42", JsonSerializer.Serialize(Some(42), options));

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Option<Guid>>("\"not-a-guid\"", options));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Option<int>>("{", options));
    }

    [Fact]
    public void OptionTypeConverter_HandlesValidNoneMalformedAndUnsupportedInputs()
    {
        var converter = new OptionTypeConverter(typeof(Option<Guid>));

        Assert.True(converter.CanConvertFrom(null, typeof(string)));
        Assert.False(converter.CanConvertFrom(null, typeof(int)));
        var id = Guid.Parse("11111111-1111-1111-1111-111111111111");
        Assert.Equal(Some(id), Assert.IsType<Option<Guid>>(
            converter.ConvertFrom(null, CultureInfo.InvariantCulture, id.ToString())));
        Assert.True(Assert.IsType<Option<Guid>>(
            converter.ConvertFrom(null, CultureInfo.InvariantCulture, " \t")).IsNone());
        Assert.Throws<FormatException>(() =>
            converter.ConvertFrom(null, CultureInfo.InvariantCulture, "not-a-guid"));
        Assert.Throws<NotSupportedException>(() =>
            converter.ConvertFrom(null, CultureInfo.InvariantCulture, 7));

        var stringConverter = new OptionTypeConverter(typeof(Option<string>));
        Assert.Equal((Option<string>)Some("value"), Assert.IsType<Option<string>>(
            stringConverter.ConvertFrom(null, CultureInfo.InvariantCulture, "value")));

        var nullableConverter = new OptionTypeConverter(typeof(Option<int?>));
        Assert.Equal((Option<int?>)Some<int?>(12), Assert.IsType<Option<int?>>(
            nullableConverter.ConvertFrom(null, CultureInfo.InvariantCulture, "12")));
    }

    [Fact]
    public void OptionTypeConverterHandlesUnsupportedInnerTypesAndNullConversionResults()
    {
        var unsupported = new OptionTypeConverter(typeof(Option<UnsupportedOptionValue>));
        var error = Assert.Throws<FormatException>(() =>
            unsupported.ConvertFrom(null, CultureInfo.InvariantCulture, "value"));
        Assert.IsType<NotSupportedException>(error.InnerException);

        var nullable = new OptionTypeConverter(typeof(Option<NullConvertedValue>));
        Assert.True(Assert.IsType<Option<NullConvertedValue>>(
            nullable.ConvertFrom(null, null, "value")).IsNone());
    }

    [Fact]
    public void ProviderTypeConverter_HandlesUnsupportedSourceAndDestination()
    {
        var converter = new ProviderTypeConverter();

        Assert.Equal(new Postgres(), converter.ConvertFrom(null, CultureInfo.InvariantCulture, "Npgsql"));
        Assert.Equal("Sqlite", converter.ConvertTo(null, CultureInfo.InvariantCulture, new Sqlite(), typeof(string)));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, CultureInfo.InvariantCulture, "Oracle"));
        Assert.Throws<NotSupportedException>(() => converter.ConvertFrom(null, CultureInfo.InvariantCulture, 1));
        Assert.Throws<NotSupportedException>(() => converter.ConvertTo(null, CultureInfo.InvariantCulture, new Sqlite(), typeof(int)));

        Assert.Null(ReadDirect(new ProviderJsonConverter(), "null", new JsonSerializerOptions()));
        Assert.Null(JsonSerializer.Deserialize<Provider>("null"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Provider>("\"\""));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Provider>("1"));
    }

    [Fact]
    public void CachingKeyConverters_HandleJsonAndTypeConversionBranches()
    {
        var key = new CachingKey("cache-key");
        Assert.Equal(key, JsonSerializer.Deserialize<CachingKey>("\"cache-key\""));
        Assert.Equal("\"cache-key\"", JsonSerializer.Serialize(key));
        Assert.Equal("null", JsonSerializer.Serialize<CachingKey?>(null));
        Assert.Null(JsonSerializer.Deserialize<CachingKey?>("null"));
        var keyConverter = Assert.IsAssignableFrom<JsonConverter<CachingKey>>(
            new CachingKeyJsonConverterFactory().CreateConverter(typeof(CachingKey), new JsonSerializerOptions()));
        Assert.Throws<JsonException>(() => ReadDirect(keyConverter, "null", new JsonSerializerOptions()));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CachingKey>("1"));

        var converter = TypeDescriptor.GetConverter(typeof(CachingKey));
        Assert.True(converter.CanConvertFrom(typeof(string)));
        Assert.True(converter.CanConvertTo(typeof(string)));
        Assert.False(converter.CanConvertFrom(typeof(int)));
        Assert.False(converter.CanConvertTo(typeof(int)));
        Assert.Equal(key, converter.ConvertFrom(null, CultureInfo.InvariantCulture, "cache-key"));
        Assert.Equal("cache-key", converter.ConvertTo(null, CultureInfo.InvariantCulture, key, typeof(string)));
        Assert.Throws<NotSupportedException>(() => converter.ConvertFrom(null, CultureInfo.InvariantCulture, 1));
        Assert.Throws<NotSupportedException>(() => converter.ConvertTo(null, CultureInfo.InvariantCulture, key, typeof(int)));
    }

    [Fact]
    public void CachingProviderConverters_HandleKnownUnknownNullAndUnsupportedBranches()
    {
        var provider = JsonSerializer.Deserialize<CachingProvider>("\"RedisCompatible\"");
        Assert.IsType<RedisCompatible>(provider);
        Assert.Equal("\"RedisCompatible\"", JsonSerializer.Serialize(provider));
        Assert.Equal("null", JsonSerializer.Serialize<CachingProvider?>(null));
        Assert.Null(JsonSerializer.Deserialize<CachingProvider?>("null"));
        var providerConverter = Assert.IsAssignableFrom<JsonConverter<CachingProvider>>(
            new CachingProviderJsonConverterFactory().CreateConverter(typeof(CachingProvider), new JsonSerializerOptions()));
        Assert.Throws<JsonException>(() => ReadDirect(providerConverter, "null", new JsonSerializerOptions()));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CachingProvider>("\"unknown\""));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CachingProvider>("{}"));
        Assert.Throws<JsonException>(() => JsonSerializer.Serialize<CachingProvider>(new UnsupportedCachingProvider()));

        var converter = TypeDescriptor.GetConverter(typeof(CachingProvider));
        Assert.IsType<Memory>(converter.ConvertFrom(null, CultureInfo.InvariantCulture, "mEmOrY"));
        Assert.Equal("RedisCompatible", converter.ConvertTo(
            null, CultureInfo.InvariantCulture, new RedisCompatible(), typeof(string)));
        Assert.Throws<FormatException>(() =>
            converter.ConvertFrom(null, CultureInfo.InvariantCulture, "unknown"));
        Assert.Throws<NotSupportedException>(() =>
            converter.ConvertFrom(null, CultureInfo.InvariantCulture, 1));
        Assert.Throws<NotSupportedException>(() =>
            converter.ConvertTo(null, CultureInfo.InvariantCulture, new Memory(), typeof(int)));
    }

    [Fact]
    public void ScheduleJsonConverters_HandleValidNullMalformedAndUnknownValues()
    {
        var parameters = new ScheduleParameters(new Dictionary<string, string> { ["timeout"] = "30" });
        var participants = new ScheduleParticipants(
            [new ScheduleParticipant(ScheduleParticipantKind.Email, "ops@example.test")]);

        Assert.Equal(parameters, JsonSerializer.Deserialize<ScheduleParameters>(JsonSerializer.Serialize(parameters)));
        Assert.Equal(participants, JsonSerializer.Deserialize<ScheduleParticipants>(JsonSerializer.Serialize(participants)));
        Assert.Null(JsonSerializer.Deserialize<ScheduleParameters?>("null"));
        Assert.Null(JsonSerializer.Deserialize<ScheduleParticipants?>("null"));
        Assert.Equal(ScheduleParameters.Empty,
            ReadDirect(new ScheduleParametersJsonConverter(), "null", new JsonSerializerOptions()));
        Assert.Equal(ScheduleParticipants.Empty,
            ReadDirect(new ScheduleParticipantsJsonConverter(), "null", new JsonSerializerOptions()));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ScheduleParameters>("{"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ScheduleParameters>("[]"));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<ScheduleParticipants>("[{\"kind\":\"robot\",\"value\":\"x\"}]"));
    }

    [Fact]
    public void ScheduleTypeConverters_HandleValidMalformedAndUnsupportedValues()
    {
        var parameters = new ScheduleParameters(new Dictionary<string, string> { ["timeout"] = "30" });
        var parameterConverter = new ScheduleParametersTypeConverter();
        Assert.Equal(ScheduleParameters.Empty, parameterConverter.ConvertFrom(
            null, CultureInfo.InvariantCulture, " "));
        Assert.Equal(parameters, parameterConverter.ConvertFrom(
            null, CultureInfo.InvariantCulture, parameters.ToJson()));
        Assert.Equal(parameters.ToJson(), parameterConverter.ConvertTo(
            null, CultureInfo.InvariantCulture, parameters, typeof(string)));
        Assert.ThrowsAny<JsonException>(() => parameterConverter.ConvertFrom(
            null, CultureInfo.InvariantCulture, "{"));
        Assert.Throws<NotSupportedException>(() => parameterConverter.ConvertFrom(
            null, CultureInfo.InvariantCulture, 1));
        Assert.Throws<NotSupportedException>(() => parameterConverter.ConvertTo(
            null, CultureInfo.InvariantCulture, parameters, typeof(int)));

        var participants = new ScheduleParticipants(
            [new ScheduleParticipant(ScheduleParticipantKind.Email, "ops@example.test")]);
        var participantConverter = new ScheduleParticipantsTypeConverter();
        Assert.Equal(ScheduleParticipants.Empty, participantConverter.ConvertFrom(
            null, CultureInfo.InvariantCulture, " "));
        Assert.Equal(participants, participantConverter.ConvertFrom(
            null, CultureInfo.InvariantCulture, participants.ToJson()));
        Assert.Equal(participants.ToJson(), participantConverter.ConvertTo(
            null, CultureInfo.InvariantCulture, participants, typeof(string)));
        Assert.Throws<FormatException>(() => participantConverter.ConvertFrom(
            null, CultureInfo.InvariantCulture, "[{\"kind\":\"robot\",\"value\":\"x\"}]"));
        Assert.Throws<NotSupportedException>(() => participantConverter.ConvertFrom(
            null, CultureInfo.InvariantCulture, 1));
        Assert.Throws<NotSupportedException>(() => participantConverter.ConvertTo(
            null, CultureInfo.InvariantCulture, participants, typeof(int)));
    }

    private static T? ReadDirect<T>(
        JsonConverter<T> converter,
        string json,
        JsonSerializerOptions options)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
        Assert.True(reader.Read());
        return converter.Read(ref reader, typeof(T), options);
    }

    private sealed class SensibleSample
    {
        [Sensible]
        public string Secret { get; set; } = "";

        public string Ordinary { get; set; } = "";

        public string? Optional { get; set; }

        [System.Text.Json.Serialization.JsonIgnore]
        public string Ignored { get; set; } = "default";
    }

    private sealed class SensibleFieldSample
    {
        [Sensible]
        public string Secret = "field-sensitive-value";
    }

    private sealed class OrdinarySample
    {
        public string Value { get; set; } = "";
    }

    private sealed class UnsupportedOptionValue;

    [TypeConverter(typeof(NullValueConverter))]
    private sealed class NullConvertedValue;

    public sealed class NullValueConverter : TypeConverter
    {
        public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) =>
            sourceType == typeof(string);

        public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) => null;
    }

    private sealed record UnsupportedCachingProvider() : CachingProvider("Unsupported");
}
