using System.Text.Json;
using System.ComponentModel;
using System.Globalization;
using Behind.Core.Common.Configuration;
using Behind.Core.Common.Converters;

namespace Behind.Tests.CoreCommon;

public class DatabaseProviderConverterTests
{
    private readonly ProviderTypeConverter _converter = new();

    [Theory]
    [InlineData("Postgres")]
    [InlineData("postgres")]
    [InlineData("PostgreSQL")]
    [InlineData("Npgsql")]
    public void ConvertFrom_PostgresNames_ReturnsPostgres(string value)
    {
        Assert.IsType<Postgres>(_converter.ConvertFrom(value));
    }

    [Theory]
    [InlineData("Sqlite")]
    [InlineData("sqlite")]
    public void ConvertFrom_SqliteNames_ReturnsSqlite(string value)
    {
        Assert.IsType<Sqlite>(_converter.ConvertFrom(value));
    }

    [Fact]
    public void ConvertFrom_UnknownProvider_ThrowsFormatException()
    {
        var exception = Assert.Throws<FormatException>(() => _converter.ConvertFrom("Oracle"));

        Assert.Contains(nameof(Postgres), exception.Message);
        Assert.Contains(nameof(Sqlite), exception.Message);
    }

    [Theory]
    [InlineData("Postgres")]
    [InlineData("Sqlite")]
    public void Json_RoundTripsProviderValue(string value)
    {
        var provider = JsonSerializer.Deserialize<Provider>($"\"{value}\"");

        Assert.NotNull(provider);
        Assert.Equal(value, provider.Value);
        Assert.Equal($"\"{value}\"", JsonSerializer.Serialize(provider));
    }

    [Fact]
    public void Json_Write_UnsupportedProvider_Throws()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Serialize<Provider>(new UnsupportedProvider()));
    }

    [Fact]
    public void Json_Read_NullProvider_ReturnsNull()
    {
        Assert.Null(JsonSerializer.Deserialize<Provider>("null"));
    }

    [Theory]
    [InlineData("123")]
    [InlineData("true")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("\"\"")]
    [InlineData("\"  \"")]
    public void Json_Read_NonStringOrEmptyProvider_Throws(string json)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Provider>(json));
    }

    [Fact]
    public void Json_Read_UnsupportedProvider_ThrowsJsonExceptionWithFormatFailure()
    {
        var exception = Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<Provider>("\"Oracle\""));

        Assert.IsType<FormatException>(exception.InnerException);
    }

    [Fact]
    public void TypeConverter_ChecksCapabilitiesAndAdditionalBranches()
    {
        var converter = Assert.IsType<ProviderTypeConverter>(
            TypeDescriptor.GetConverter(typeof(Provider)));

        Assert.True(converter.CanConvertFrom(null, typeof(string)));
        Assert.True(converter.CanConvertTo(null, typeof(string)));
        Assert.False(converter.CanConvertFrom(null, typeof(int)));
        Assert.Equal("Sqlite", converter.ConvertTo(
            null, CultureInfo.InvariantCulture, new Sqlite(), typeof(string)));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(
            null, CultureInfo.InvariantCulture, ""));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(
            null, CultureInfo.InvariantCulture, "Oracle"));
    }

    private sealed record UnsupportedProvider() : Provider("Unsupported");
}
