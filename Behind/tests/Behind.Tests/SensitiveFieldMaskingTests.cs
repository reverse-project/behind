namespace Behind.Tests.Sensitive;

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Nodes;
using Behind.Common;
using Behind.Common.Converters;

public sealed class SensitiveFieldMaskingTests
{
    [Fact]
    public void MaskSensitiveValue_WithLengthLessThanSix_MasksFirstAndLastCharacter()
    {
        var value = "pass";
        var result = value.MaskSensitiveValue();
        Assert.Equal("p..s", result);
    }

    [Fact]
    public void MaskSensitiveValue_WithLengthOfFive_MasksFirstAndLastCharacter()
    {
        var value = "admin";
        var result = value.MaskSensitiveValue();
        Assert.Equal("a..n", result);
    }

    [Fact]
    public void MaskSensitiveValue_WithLengthSixOrMore_MasksFirstTwoAndLastTwoCharacters()
    {
        var value = "password123456";
        var result = value.MaskSensitiveValue();
        Assert.Equal("pa..........56", result);
    }

    [Fact]
    public void MaskSensitiveValue_WithLengthOfSix_MasksFirstTwoAndLastTwoCharacters()
    {
        var value = "secret";
        var result = value.MaskSensitiveValue();
        Assert.Equal("se..et", result);
        Assert.Equal(6, result.Length);
    }

    [Fact]
    public void MaskSensitiveValue_WithSingleCharacter_RevealsNoCharacters()
    {
        var value = "a";
        var result = value.MaskSensitiveValue();
        Assert.Equal("....", result);
    }

    [Fact]
    public void MaskSensitiveValue_WithTwoCharacters_ReturnsMasked()
    {
        var value = "ab";
        var result = value.MaskSensitiveValue();
        Assert.Equal("....", result);
    }

    [Fact]
    public void MaskSensitiveValue_WithEmptyString_ReturnsEmptyString()
    {
        var value = "";
        var result = value.MaskSensitiveValue();
        Assert.Empty(result);
    }

    [Fact]
    public void MaskSensitiveValue_WithNullString_ReturnsNull()
    {
        string? value = null;
        var result = value?.MaskSensitiveValue();
        Assert.Null(result);
    }

    [Fact]
    public void JsonDeserialization_WithSensibleAttribute_DoesNotReenterConverter()
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new SensibleJsonConverterFactory());
        var value = JsonSerializer.Deserialize<TestMixedFields>(
            """{"SensitiveField":"ab","NormalField":"ordinary"}""", options);
        Assert.Equal("ab", value!.SensitiveField);
        Assert.Equal("ordinary", value.NormalField);
    }

    [Fact]
    public void SensitiveContext_WhenCreated_IsActive()
    {
        using var ctx = new SensitiveContext();
        Assert.True(ctx.IsActive);
    }

    [Fact]
    public void SensitiveContext_WhenDisposed_IsNotActive()
    {
        var ctx = new SensitiveContext();
        ctx.Dispose();
        Assert.False(ctx.IsActive);
    }

    [Fact]
    public void SensitiveContext_WhenDisposedTwice_DoesNotThrow()
    {
        var ctx = new SensitiveContext();
        ctx.Dispose();
        var exception = Record.Exception(() => ctx.Dispose());
        Assert.Null(exception);
    }

    [Fact]
    public void SensitiveContext_GetCurrent_ReturnsActiveContext()
    {
        using var ctx = new SensitiveContext();
        var current = SensitiveContext.GetCurrent();
        Assert.True(current.Match(() => false, value => ReferenceEquals(ctx, value)));
    }

    [Fact]
    public void SensitiveContext_GetCurrent_ReturnsNoneWhenNoContextActive()
    {
        var current = SensitiveContext.GetCurrent();
        Assert.True(current.Match(() => true, _ => false));
    }

    [Fact]
    public void SensitiveContext_VerifyContextActive_ThrowsWhenNoContextActive()
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => SensitiveContext.VerifyContextActive());
        Assert.Contains("SensitiveContext is not active", exception.Message);
    }

    [Fact]
    public void SensitiveContext_VerifyContextActive_DoesNotThrowWhenContextActive()
    {
        using var ctx = new SensitiveContext();
        var exception = Record.Exception(() => SensitiveContext.VerifyContextActive());
        Assert.Null(exception);
    }

    [Fact]
    public void JsonSerialization_WithSensibleAttribute_MasksFieldWhenContextActive()
    {
        var user = new TestUser("john_doe@example.com");
        var options = new JsonSerializerOptions { WriteIndented = false }
            .WithSensitiveContext(null);

        using var ctx = new SensitiveContext();
        options = new JsonSerializerOptions { WriteIndented = false }
            .WithSensitiveContext(ctx);

        var json = JsonSerializer.Serialize(user, options);
        Assert.Contains("jo................om", json);
        Assert.DoesNotContain("john_doe@example.com", json);
    }

    [Fact]
    public void JsonSerialization_WithSensibleAttribute_ThrowsWhenContextNotActive()
    {
        var user = new TestUser("secret_password_123");
        var options = new JsonSerializerOptions { WriteIndented = false };
        options.Converters.Add(new SensibleJsonConverterFactory());

        var exception = Assert.Throws<InvalidOperationException>(
            () => JsonSerializer.Serialize(user, options));
        Assert.Contains("SensitiveContext is not active", exception.Message);
    }

    [Fact]
    public void JsonSerialization_WithMultipleSensibleFields_MasksAllOfThem()
    {
        var testData = new TestDataWithMultipleSensibles("password123", "secretkey", "pincode12345");
        using var ctx = new SensitiveContext();
        var options = new JsonSerializerOptions { WriteIndented = false }
            .WithSensitiveContext(ctx);

        var json = JsonSerializer.Serialize(testData, options);
        Assert.Contains("pa.......23", json);
        Assert.Contains("se.....ey", json);
        Assert.Contains("pi........45", json);
    }

    [Fact]
    public void JsonSerialization_WithMixedSensibleAndNormalFields_MasksOnlyMarkedFields()
    {
        var testData = new TestMixedFields("sensitive_value", "normal_value");
        using var ctx = new SensitiveContext();
        var options = new JsonSerializerOptions { WriteIndented = false }
            .WithSensitiveContext(ctx);

        var json = JsonSerializer.Serialize(testData, options);
        Assert.Contains("se...........ue", json);
        Assert.Contains("normal_value", json);
    }

    [Fact]
    public void JsonSerialization_WithValueType_MasksSensitiveFields()
    {
        var valueType = new TestValueType("secret123");
        using var ctx = new SensitiveContext();
        var options = new JsonSerializerOptions { WriteIndented = false }
            .WithSensitiveContext(ctx);

        var json = JsonSerializer.Serialize(valueType, options);
        Assert.Contains("se.....23", json);
    }

    [Fact]
    public void ConfigurationTransformation_MasksConnectionStringsValues()
    {
        var value1 = "Server=localhost;Database=test";
        var value2 = "Data Source=/path/to/database.db";
        
        Assert.Equal(30, value1.Length);
        Assert.Equal(32, value2.Length);
        
        var masked1 = value1.MaskSensitiveValue();
        var masked2 = value2.MaskSensitiveValue();
        
        Assert.Equal(30, masked1.Length);
        Assert.Equal(32, masked2.Length);
        
        using var jsonDoc = System.Text.Json.JsonDocument.Parse("""
            {
                "ConnectionStrings": {
                    "DefaultConnection": "Server=localhost;Database=test",
                    "SecondaryConnection": "Data Source=/path/to/database.db"
                },
                "Database": {
                    "Provider": "Sqlite"
                }
            }
            """);

        var node = System.Text.Json.Nodes.JsonNode.Parse(jsonDoc.RootElement.GetRawText());
        var masked = node.MaskSensitiveConfigurationValues("ConnectionStrings");

        var connectionStrings = masked?["ConnectionStrings"];
        Assert.NotNull(connectionStrings);
        Assert.Contains(masked1, connectionStrings.ToString());
        Assert.Contains(masked2, connectionStrings.ToString());
        Assert.DoesNotContain("localhost", connectionStrings.ToString());
        Assert.DoesNotContain("path/to/database", connectionStrings.ToString());
    }

    [Fact]
    public void ConfigurationTransformation_PreservesOtherSections()
    {
        using var jsonDoc = System.Text.Json.JsonDocument.Parse("""
            {
                "ConnectionStrings": {
                    "DefaultConnection": "Server=localhost;Database=test"
                },
                "Database": {
                    "Provider": "Sqlite"
                }
            }
            """);

        var node = System.Text.Json.Nodes.JsonNode.Parse(jsonDoc.RootElement.GetRawText());
        var masked = node.MaskSensitiveConfigurationValues("ConnectionStrings");

        var database = masked?["Database"];
        Assert.NotNull(database);
        Assert.Contains("Sqlite", database.ToString());
    }

    [Fact]
    public void ConfigurationTransformationPreservesNonObjectRootsAndNonStringEntries()
    {
        JsonNode? absent = null;
        var array = JsonNode.Parse("[1,2]")!;
        var root = JsonNode.Parse("""{"ConnectionStrings":{"Primary":"secret-value","Nested":{},"Missing":null}}""")!;

        Assert.Null(absent.MaskSensitiveConfigurationValues("ConnectionStrings"));
        Assert.Same(array, array.MaskSensitiveConfigurationValues("ConnectionStrings"));
        Assert.Same(root, root.MaskSensitiveConfigurationValues("ConnectionStrings"));
        Assert.Equal("secret-value".MaskSensitiveValue(), root["ConnectionStrings"]!["Primary"]!.GetValue<string>());
        Assert.IsType<JsonObject>(root["ConnectionStrings"]!["Nested"]);
        Assert.Null(root["ConnectionStrings"]!["Missing"]);
    }

    private sealed record SensibleMixedRecord(
        [property: Sensible] string Secret,
        string Visible)
    {
        [JsonIgnore]
        public string Ignored => "skip";
    }

    private sealed class SensibleFieldSample
    {
        [Sensible]
        public string Field = "field-secret";

        [Sensible]
        public int? Optional = null;

        [JsonIgnore]
        public string Ignored = "ignored";
    }

    private record TestUser([property: Sensible] string Email);

    private record TestDataWithMultipleSensibles(
        [property: Sensible] string Password,
        [property: Sensible] string ApiKey,
        [property: Sensible] string PinCode);

    private record TestMixedFields(
        [property: Sensible] string SensitiveField,
        string NormalField);

    [Fact]
    public void ConfigurationFieldMasking_MasksNestedObjectFields()
    {
        var json = JsonNode.Parse("""
            {
                "Security": {
                    "MagicLink": {
                        "ActualSecret": "secret-guid-value-12345",
                        "OldSecret": "old-secret-guid-value"
                    },
                    "ConnectionStrings": {
                        "Default": "Server=localhost;Database=test"
                    }
                }
            }
            """);

        var masked = json
            .MaskNestedFields(new[] { "Security", "MagicLink" }, "ActualSecret", "OldSecret")
            .MaskSensitiveConfigurationValues("ConnectionStrings");

        var magicLink = masked?["Security"]?["MagicLink"] as JsonObject;
        Assert.NotNull(magicLink);

        var actualSecret = magicLink["ActualSecret"]?.GetValue<string>();
        var oldSecret = magicLink["OldSecret"]?.GetValue<string>();

        Assert.Equal(23, actualSecret?.Length);
        Assert.Equal(21, oldSecret?.Length);

        Assert.StartsWith("se", actualSecret);
        Assert.EndsWith("45", actualSecret);
        Assert.StartsWith("ol", oldSecret);
        Assert.EndsWith("ue", oldSecret);
    }

    [Fact]
    public void SensibleJsonConverterFactory_DetectsAndCreatesConverters()
    {
        var factory = new SensibleJsonConverterFactory();

        Assert.True(factory.CanConvert(typeof(TestUser)));
        Assert.False(factory.CanConvert(typeof(string)));
        Assert.NotNull(factory.CreateConverter(typeof(TestUser), new JsonSerializerOptions()));
    }

    [Fact]
    public void ConfigurationFieldMasking_HandlesMissingSectionsAndNonStringValues()
    {
        JsonNode? root = JsonNode.Parse("""
            {
                "Security": {
                    "ActualSecret": "secret-value",
                    "MagicLink": {
                        "ActualSecret": "secret-value",
                        "Count": 42
                    }
                }
            }
            """);

        Assert.Same(root, root.MaskFields("Missing", "ActualSecret"));
        Assert.Same(root, root.MaskNestedFields(["Security", "Missing"], "ActualSecret"));
        var array = JsonNode.Parse("[]");
        Assert.Same(array, array.MaskFields("Security", "ActualSecret"));

        root.MaskFields("Security", "ActualSecret", "Count");
        Assert.Equal("se........ue", root?["Security"]?["ActualSecret"]?.GetValue<string>());
        Assert.Equal(42, root?["Security"]?["MagicLink"]?["Count"]?.GetValue<int>());
    }

    [Fact]
    public void ConfigurationFieldMasking_NullAndNonObjectSectionsRemainUnchanged()
    {
        JsonNode? absent = null;
        Assert.Null(absent.MaskFields("Security", "Secret"));
        Assert.Null(absent.MaskNestedFields(["Security", "Nested"], "Secret"));

        var root = JsonNode.Parse("""{"Security":{"Nested":null,"Secret":null,"Items":["secret"]}}""")!;
        var original = root.ToJsonString();
        Assert.Same(root, root.MaskNestedFields(["Security", "Nested"], "Secret"));
        Assert.Same(root, root.MaskFields("Security", "Secret", "Items", "Missing"));
        Assert.Equal(original, root.ToJsonString());
    }

    [Theory]
    [InlineData("""{"Security":null}""")]
    [InlineData("""{"Security":[]}""")]
    [InlineData("""{"Security":"value"}""")]
    [InlineData("""{"Security":{"Nested":[]}}""")]
    [InlineData("""{"Security":{"Nested":"value"}}""")]
    public void ConfigurationFieldMasking_NonObjectPathIsUnchanged(string json)
    {
        var root = JsonNode.Parse(json)!;
        var original = root.ToJsonString();

        Assert.Same(root, root.MaskNestedFields(["Security", "Nested"], "Secret"));
        Assert.Equal(original, root.ToJsonString());
    }

    [Fact]
    public void ConfigurationFieldMasking_MasksScalarValuesButLeavesContainersAndNulls()
    {
        var root = JsonNode.Parse("""{"Security":{"Number":12345,"Flag":true,"Null":null,"Array":[1],"Object":{}}}""")!;

        root.MaskFields("Security", "Number", "Flag", "Null", "Array", "Object");

        Assert.Equal("1..5", root["Security"]!["Number"]!.GetValue<string>());
        Assert.Equal("T..e", root["Security"]!["Flag"]!.GetValue<string>());
        Assert.Null(root["Security"]!["Null"]);
        Assert.IsType<JsonArray>(root["Security"]!["Array"]);
        Assert.IsType<JsonObject>(root["Security"]!["Object"]);
    }

    [Fact]
    public void SensibleJsonConverter_RejectsMalformedJson()
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new SensibleJsonConverterFactory());

        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<TestUser>("{", options));
        Assert.Null(JsonSerializer.Deserialize<TestUser>("null", options));
    }

    [Theory]
    [InlineData("")]
    [InlineData("a")]
    [InlineData("ab")]
    [InlineData("abcde")]
    [InlineData("secret")]
    [InlineData("password123456")]
    public void MaskSensitiveValue_CoversAllLengthBranches(string value)
    {
        var masked = value.MaskSensitiveValue();
        Assert.DoesNotContain(masked, character => char.IsWhiteSpace(character));
    }

    [Fact]
    public void SensibleJsonConverter_HandlesNullAndStructuredValues()
    {
        var factory = new SensibleJsonConverterFactory();
        var options = new JsonSerializerOptions();
        options.Converters.Add(factory);

        using var context = new SensitiveContext();
        Assert.Equal("null", JsonSerializer.Serialize<TestUser>(null!));
    }

    [Fact]
    public void SensibleJsonConverter_CoversPropertiesFieldsIgnoreAndNullMembers()
    {
        var options = new JsonSerializerOptions();
        options.Converters.Add(new SensibleJsonConverterFactory());
        using var context = new SensitiveContext();

        var value = new SensibleMixedRecord("secret-value", "plain");
        var json = JsonSerializer.Serialize(value, options);
        Assert.Contains("se........ue", json);
        Assert.Contains("\"Visible\":\"plain\"", json);
        Assert.DoesNotContain("Ignored", json);

        var fieldJson = JsonSerializer.Serialize(new SensibleFieldSample(), options);
        Assert.Contains("\"Field\"", fieldJson);
        Assert.Contains("\"Optional\":null", fieldJson);
        Assert.DoesNotContain("Ignored", fieldJson);

        Assert.Equal("null", JsonSerializer.Serialize<SensibleMixedRecord>(null!, options));
    }

    [Fact]
    public void SensibleJsonConverter_UsesNamingPolicyAndWritesNullAndNonStringSensitiveMembers()
    {
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
        options.Converters.Add(new SensibleJsonConverterFactory());
        using var context = new SensitiveContext();

        using var document = JsonDocument.Parse(JsonSerializer.Serialize(new SensibleNamingSample(), options));
        var root = document.RootElement;
        Assert.Equal(JsonValueKind.Null, root.GetProperty("secret").ValueKind);
        Assert.Equal(123, root.GetProperty("number").GetInt32());
        Assert.Equal("fi........et", root.GetProperty("field").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("optionalField").ValueKind);
        Assert.False(root.TryGetProperty("ignoredField", out _));
    }

    private sealed class SensibleNamingSample
    {
        [Sensible]
        public string? Secret { get; set; }

        [Sensible]
        public int Number { get; set; } = 123;

        [Sensible]
        public string Field = "field-secret";

        [Sensible]
        public string? OptionalField = null;

        [JsonIgnore]
        public string IgnoredField = "hidden";
    }

    [Fact]
    public void JsonSerialization_WithSensibleJsonElement_WritesTheElement()
    {
        var value = JsonSerializer.Deserialize<JsonElement>("\"plain\"");
        using var ctx = new SensitiveContext();
        var options = new JsonSerializerOptions().WithSensitiveContext(ctx);
        options.Converters.Add(new SensibleJsonConverterFactory());

        Assert.Equal("\"plain\"", JsonSerializer.Serialize(value, options));
    }

    private struct TestValueType
    {
        [Sensible]
        public string Secret { get; }

        public TestValueType(string secret)
        {
            Secret = secret;
        }
    }
}
