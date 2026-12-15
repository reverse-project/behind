using System.ComponentModel;
using System.Text.Json;
using Behind.Common;
using Behind.Core.Common.Configuration;
using Behind.Core.Common.Converters;

namespace Behind.Tests.CoreCommon;

public sealed class DatabaseKeyTests
{
    [Theory]
    [InlineData("")]
    [InlineData(".1")]
    public void VersionedKey_NullableKeyConverterCannotProduceAMissingKey(string text)
    {
        Assert.Throws<ArgumentException>(() =>
        {
            VersionedKey<int?>? key = text;
        });
    }

    [Fact]
    public void VersionedKey_NullKeyFormatsDifferentlyForUnversionedAndVersionedKeys()
    {
        Assert.Null((string?)new VersionedKey<string?>(null));
        Assert.Equal(".2", (string?)new VersionedKey<string?>(null, 2));
    }

    [Fact]
    public void VersionedKey_TryParseUnversionedKeyReturnsDefaultVersion()
    {
        Assert.True(VersionedKey<int>.TryParse<int>("42", out var key));
        Assert.Equal(new VersionedKey<int>(42), key);
    }

    [Fact]
    public void TypeConverter_IsDiscoverableAndCreatesDatabaseKey()
    {
        var converter = TypeDescriptor.GetConverter(typeof(DatabaseKey));

        Assert.IsType<DatabaseKeyTypeConverter>(converter);
        Assert.Equal(new DatabaseKey("Main"), converter.ConvertFromInvariantString("Main"));
    }

    [Fact]
    public void Json_RoundTripsAsTheExistingStringFormat()
    {
        var key = new DatabaseKey("Main");

        Assert.Equal("\"Main\"", JsonSerializer.Serialize(key));
        Assert.Equal(key, JsonSerializer.Deserialize<DatabaseKey>("\"Main\""));
        Assert.Equal("Main", key.ToString());
        string value = key;
        Assert.Equal("Main", value);
    }

    [Theory]
    [InlineData("123")]
    [InlineData("\"\"")]
    [InlineData("\" \"")]
    public void Json_RejectsInvalidKeys(string json)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DatabaseKey>(json));
    }

    [Fact]
    public void Json_NullKeyReturnsNull()
    {
        Assert.Null(JsonSerializer.Deserialize<DatabaseKey?>("null"));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("{")]
    public void Json_RejectsUnsupportedTokensAndMalformedInput(string json)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DatabaseKey>(json));
    }

    [Fact]
    public void TypeConverter_UnsupportedSourceTypeUsesBaseBehavior()
    {
        var converter = TypeDescriptor.GetConverter(typeof(DatabaseKey));

        Assert.False(converter.CanConvertFrom(typeof(int)));
        Assert.Throws<NotSupportedException>(() => converter.ConvertFrom(42));
    }

    [Fact]
    public void Configuration_KeepsKeyPropertyNameAndUsesDatabaseKey()
    {
        Assert.Equal(typeof(Option<DatabaseKey>), typeof(DatabaseConfiguration).GetProperty("Key")!.PropertyType);
    }

    [Fact]
    public void VersionedKey_ConvertsUnversionedAndVersionedValues()
    {
        var key = Guid.Parse("11111111-1111-1111-1111-111111111111");
        VersionedKey<Guid>? unversioned = key.ToString();
        VersionedKey<Guid>? versioned = $"{key}.7";
        string? unversionedText = unversioned;
        string? versionedText = versioned;

        Assert.Equal(new VersionedKey<Guid>(key), unversioned);
        Assert.Equal(new VersionedKey<Guid>(key, 7), versioned);
        Assert.Equal(key.ToString(), unversionedText);
        Assert.Equal($"{key}.7", versionedText);
        Assert.Equal(new VersionedKey<Guid>(key), VersionedKey<Guid>.Parse<Guid>(key.ToString()));
    }

    [Fact]
    public void VersionedKey_TryParseReturnsParsedKeyForValidValues()
    {
        const string text = "11111111-1111-1111-1111-111111111111.7";

        Assert.True(VersionedKey<Guid>.TryParse<Guid>(text, out var parsed));
        Assert.Equal(new VersionedKey<Guid>(Guid.Parse(text[..36]), 7), parsed);
    }

    [Fact]
    public void VersionedKey_InvalidKeyConversionThrows()
    {
        Assert.Throws<FormatException>(() =>
        {
            VersionedKey<Guid>? ignored = "not-a-guid";
        });
    }

    [Theory]
    [InlineData("11111111-1111-1111-1111-111111111111.invalid")]
    [InlineData("11111111-1111-1111-1111-111111111111.1.2")]
    public void VersionedKey_InvalidVersionConversionThrows(string value)
    {
        Assert.Throws<ArgumentException>(() =>
        {
            VersionedKey<Guid>? ignored = value;
        });
    }

    [Fact]
    public void VersionedKey_NullStringConvertsToNull()
    {
        string? value = null;
        VersionedKey<Guid>? key = value;

        Assert.Null(key);
        Assert.Null((string?)key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-guid")]
    public void VersionedKey_TryParseMalformedGuidPropagatesFormatException(string value)
    {
        Assert.Throws<FormatException>(() => VersionedKey<Guid>.TryParse<Guid>(value, out _));
    }

    [Theory]
    [InlineData("11111111-1111-1111-1111-111111111111.")]
    [InlineData("11111111-1111-1111-1111-111111111111.9223372036854775808")]
    [InlineData("11111111-1111-1111-1111-111111111111.1.2")]
    public void VersionedKey_TryParseMalformedVersionPropagatesArgumentException(string value)
    {
        Assert.Throws<ArgumentException>(() => VersionedKey<Guid>.TryParse<Guid>(value, out _));
    }

    [Fact]
    public void VersionedKey_TryParseNullThrows()
    {
        Assert.Throws<ArgumentNullException>(() => VersionedKey<Guid>.TryParse<Guid>(null!, out _));
    }

    [Theory]
    [InlineData("0", 0L)]
    [InlineData("-1", -1L)]
    [InlineData("9223372036854775807", long.MaxValue)]
    public void VersionedKey_AcceptsSignedAndBoundaryVersions(string version, long expected)
    {
        const string key = "11111111-1111-1111-1111-111111111111";
        VersionedKey<Guid>? parsed = $"{key}.{version}";

        Assert.Equal(expected, parsed!.Version);
        Assert.Equal(expected == 0 ? key : $"{key}.{version}", (string?)parsed);
    }

    [Fact]
    public void VersionedKey_TryParseUnsupportedKeyTypeThrows()
    {
        Assert.Throws<NotSupportedException>(() => VersionedKey<object>.TryParse<object>("key", out _));
    }
}
