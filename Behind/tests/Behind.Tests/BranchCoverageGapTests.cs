using System.Text.Json;
using System.Text.Json.Nodes;
using System.Reflection;
using Behind.Common.Converters;
using Behind.Core.Common.Configuration;
using Behind.Core.WebApi.Settings;

namespace Behind.Tests;

public sealed class BranchCoverageGapTests
{
    [Fact]
    public void KnownSettingsFindAndActualPath_CoverObjectsArraysAndMissingNodes()
    {
        var root = JsonNode.Parse("""
            {"Backend":{"Modules":{"Forum":false},"Mcp":{"Enabled":true},"Accounts":{"Password":true}},
             "Items":[{"Name":"A"},{"Name":"B"}]}
            """)!.AsObject();

        Assert.True(KnownSettings.FindNode(root, "Backend:Modules:Forum").Match(() => false, node => node is JsonValue));
        Assert.True(KnownSettings.FindNode(root, "Items:1:Name").Match(() => false, node => (string?)node == "B"));
        Assert.True(KnownSettings.FindNode(root, "Items:-1").Match(() => true, _ => false));
        Assert.True(KnownSettings.FindNode(root, "Missing:Value").Match(() => true, _ => false));
        Assert.Equal("Backend:Modules:Forum", KnownSettings.ActualPath(root, "backend:modules:forum"));
        Assert.Equal("Items:1:Name", KnownSettings.ActualPath(root, "Items:1:Name"));
        Assert.Equal("Missing:Value", KnownSettings.ActualPath(root, "Missing:Value"));
    }

    [Theory]
    [InlineData("backend.json", "Backend")]
    [InlineData("security.json", "Security")]
    [InlineData("database.json", "Database")]
    [InlineData("caching.json", "Caching")]
    [InlineData("frontend.json", "Frontend")]
    [InlineData("appsettings.json", "AllowedHosts")]
    [InlineData("unknown.json", "Unknown")]
    public void KnownSettingsFields_CoverKnownAndUnknownFiles(string file, string section)
    {
        var root = JsonNode.Parse("{}")!.AsObject();
        var fields = KnownSettings.Fields(root, file, [], null);

        Assert.NotNull(fields);
        Assert.All(fields, field => Assert.False(string.IsNullOrWhiteSpace(field.Path)));
        Assert.DoesNotContain(fields, field => field.Path.Contains(section, StringComparison.OrdinalIgnoreCase) && section == "Unknown");
    }

    [Fact]
    public void PlanChanges_CoversOverlapsDuplicatesMissingAndManagedPaths()
    {
        var root = JsonNode.Parse("""
            {"Backend":{"Accounts":{"Password":true},"Modules":{"forum":true},"Mcp":{"Enabled":true}},
             "Security":{"Jwt":{"Issuer":"Behind"}}}
            """)!.AsObject();
        static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

        Assert.True(root.PlanChanges("backend.json", new Dictionary<string, JsonElement>
        {
            ["Backend:Accounts:Password"] = Json("false")
        }, ["forum"], null).Match(() => false, _ => true));
        Assert.True(root.PlanChanges("backend.json", new Dictionary<string, JsonElement>
        {
            ["Backend:Modules:forum"] = Json("false")
        }, ["forum"], null).Match(() => false, _ => true));
        Assert.True(root.PlanChanges("backend.json", new Dictionary<string, JsonElement>
        {
            ["Backend:Accounts"] = Json("{}"),
            ["Backend:Accounts:Password"] = Json("false")
        }).Match(() => true, _ => false));
        Assert.True(root.PlanChanges("backend.json", new Dictionary<string, JsonElement>
        {
            ["Backend:Accounts:Password"] = Json("false"),
            ["backend:accounts:password"] = Json("true")
        }).Match(() => true, _ => false));
        Assert.True(root.PlanChanges("other.json", new Dictionary<string, JsonElement>
        {
            ["Backend:Modules:unknown"] = Json("true")
        }, ["forum"], null).Match(() => true, _ => false));
    }

    [Fact]
    public void OpenTelemetryNormalization_CoversNullWhitespaceAndInvalidBranches()
    {
        var request = new OpenTelemetrySettingsRequest(
            " ",
            false,
            new OpenTelemetryExporterSettingsRequest(false, " ", " HttpProtobuf ", null),
            new OpenTelemetryExporterSettingsRequest(false, null, null, null),
            new OpenTelemetryLoggingSettingsRequest(false, null, null, null, null, null, null));

        var normalized = request.ToNormalizedRequest();
        Assert.True(normalized.Match(() => false, _ => true));
        Assert.True((request with { Traces = null }).ToNormalizedRequest().Match(() => true, _ => false));
        Assert.True((request with { Metrics = null }).ToNormalizedRequest().Match(() => true, _ => false));
        Assert.True((request with { Logging = null }).ToNormalizedRequest().Match(() => true, _ => false));
    }

    [Fact]
    public void SerilogMaskAndMerge_CoversMalformedValidAndAmbiguousBranches()
    {
        Assert.True(SerilogSettings.Merge(
            JsonNode.Parse("""[{"Name":"A","Args":{"Password":"abcdef"}}]""")!,
            JsonDocument.Parse("""[{"Name":"A","Args":{"Password":"a....."}}]""").RootElement).Match(
                () => false,
                node => node[0]?["Args"]?["Password"]?.GetValue<string>() == "a....."));
        Assert.True(SerilogSettings.Merge(
            new JsonArray(),
            JsonDocument.Parse("""{"Name":"A"}""").RootElement).Match(() => true, _ => false));
        Assert.True(SerilogSettings.Merge(
            new JsonArray(),
            JsonDocument.Parse("""[123]""").RootElement).Match(() => true, _ => false));
        Assert.True(SerilogSettings.Merge(
            new JsonArray(),
            JsonDocument.Parse("""[{"Name":""}]""").RootElement).Match(() => true, _ => false));
    }

    [Theory]
    [InlineData("....", true)]
    [InlineData("ab", false)]
    [InlineData("a....", false)]
    [InlineData("a..b", true)]
    [InlineData("abcdef", false)]
    [InlineData("ab....yz", true)]
    [InlineData("xx..yy", true)]
    [InlineData("plain", false)]
    public void SerilogSensitiveMaskShapes_CoverLengthAndCharacterBranches(string text, bool expected)
    {
        var method = typeof(SerilogSettings).GetMethod("IsSensitiveMask",
            BindingFlags.NonPublic | BindingFlags.Static)!;
        var result = Assert.IsType<bool>(method.Invoke(null, [text]));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(typeof(int), "int")]
    [InlineData(typeof(long), "long")]
    [InlineData(typeof(bool), "bool")]
    [InlineData(typeof(string), "string")]
    [InlineData(typeof(Guid), "Guid")]
    [InlineData(typeof(int?), "Int32?")]
    public void FilterSafeTypeName_CoversPrimitiveNullableAndFallbackBranches(Type type, string expected)
    {
        var assembly = AppDomain.CurrentDomain.GetAssemblies()
            .Single(assembly => assembly.GetName().Name == "Behind.Common.Database");
        var filterType = assembly.GetType("Behind.Common.Database.FilterExtensions")!;
        var method = filterType.GetMethod("GetSafeTypeName",
            BindingFlags.NonPublic | BindingFlags.Static)!;
        var result = Assert.IsType<string>(method.Invoke(null, [type]));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("....", true)]
    [InlineData("a", false)]
    [InlineData("ab", false)]
    [InlineData("abc", false)]
    [InlineData("abcd", false)]
    [InlineData("abcde", false)]
    [InlineData("abcdef", false)]
    [InlineData("a..b", true)]
    [InlineData("ab....yz", true)]
    [InlineData("plain", false)]
    public void SettingsSensitiveMaskShapes_CoverAllMaskLengths(string text, bool expected)
    {
        var settingsType = typeof(SettingsChangeExtensions);
        var method = settingsType.GetMethod("IsSensitiveMask",
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.Equal(expected, Assert.IsType<bool>(method.Invoke(null, [text])));
    }

    [Fact]
    public void SensibleJsonConverter_CoversCanConvertAndSerializationModes()
    {
        var factory = new SensibleJsonConverterFactory();
        Assert.True(factory.CanConvert(typeof(SensibleSample)));
        Assert.False(factory.CanConvert(typeof(int)));
        Assert.NotNull(factory.CreateConverter(typeof(SensibleSample), new JsonSerializerOptions()));

        var options = new JsonSerializerOptions();
        options.Converters.Add(factory);
        using (new SensitiveContext())
        {
            Assert.NotNull(JsonSerializer.SerializeToNode(new SensibleSample("normal"), options));
        }
    }

    private sealed record SensibleSample([property: Sensible] string Value);
}
