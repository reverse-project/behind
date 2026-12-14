using System.ComponentModel;
using System.Globalization;
using System.Text.Json;
using Behind.Common.Configuration;
using Behind.Common.Converters;

namespace Behind.Tests.Common;

public sealed class CachingProviderTests
{
    [Theory]
    [InlineData("Memory", "Memory")]
    [InlineData("RedisCompatible", "RedisCompatible")]
    [InlineData("memory", "Memory")]
    [InlineData("rediscompatible", "RedisCompatible")]
    public void ProviderRoundTripsThroughTypeDescriptorAndJson(string name, string canonical)
    {
        var converter = TypeDescriptor.GetConverter(typeof(CachingProvider));
        var provider = Assert.IsAssignableFrom<CachingProvider>(converter.ConvertFromInvariantString(name));
        Assert.Equal(canonical, provider.GetType().Name);
        Assert.Equal(canonical, converter.ConvertToInvariantString(provider));
        Assert.Equal(canonical, provider.ToString());
        Assert.Equal($"\"{canonical}\"", JsonSerializer.Serialize(provider));
        Assert.Equal(provider, JsonSerializer.Deserialize<CachingProvider>($"\"{name}\""));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Unknown")]
    [InlineData("999")]
    public void InvalidProvidersAreRejected(string value)
    {
        Assert.Throws<FormatException>(() =>
            TypeDescriptor.GetConverter(typeof(CachingProvider)).ConvertFromInvariantString(value));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CachingProvider>($"\"{value}\""));
    }

    [Fact]
    public void KeyRoundTripsAndConfigurationHasOnlyProviderAndKey()
    {
        var converter = TypeDescriptor.GetConverter(typeof(CachingKey));
        var key = Assert.IsType<CachingKey>(converter.ConvertFromInvariantString("Valkey"));
        Assert.Equal("Valkey", converter.ConvertToInvariantString(key));
        Assert.Equal("\"Valkey\"", JsonSerializer.Serialize(key));
        Assert.Equal(key, JsonSerializer.Deserialize<CachingKey>("\"Valkey\""));
        Assert.Equal(new[] { "Key", "Provider" }, typeof(CachingConfiguration)
            .GetProperties().Select(property => property.Name).Order());
    }

    [Fact]
    public void ConfigurationDefaultsToMemory()
    {
        Assert.IsType<Memory>(new CachingConfiguration().Provider);
        Assert.IsType<Memory>(JsonSerializer.Deserialize<CachingConfiguration>("{}")!.Provider);
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CachingProvider>("42"));
    }

    [Fact]
    public void CachingConverter_ChecksCapabilitiesAndConvertBranches()
    {
        var converter = new CachingProviderTypeConverter();

        Assert.True(converter.CanConvertFrom(null, typeof(string)));
        Assert.True(converter.CanConvertTo(null, typeof(string)));
        Assert.False(converter.CanConvertFrom(null, typeof(int)));
        Assert.IsType<Memory>(converter.ConvertFrom(null, CultureInfo.InvariantCulture, "MEMORY"));
        Assert.IsType<RedisCompatible>(converter.ConvertFrom(null, CultureInfo.InvariantCulture, "rediscompatible"));
        Assert.Equal("Memory", converter.ConvertTo(null, CultureInfo.InvariantCulture, new Memory(), typeof(string)));
        Assert.Throws<FormatException>(() => converter.ConvertFrom(null, CultureInfo.InvariantCulture, ""));
        var exception = Record.Exception(() =>
            converter.ConvertFrom(null, CultureInfo.InvariantCulture, 123));
        Assert.IsAssignableFrom<NotSupportedException>(exception);
    }
}
