using System.Collections.Immutable;
using System.Text.Json;
using Behind.Common;
using Behind.Operator.Common;

namespace Behind.Tests.Operator;

public sealed class OperatorJsonNodeExecutorTests
{
    [Theory]
    [InlineData("{\"x\":[1,true,null]}", true)]
    [InlineData("\"hello\"", true)]
    [InlineData("{\"x\":}", false)]
    [InlineData("true false", false)]
    [InlineData("", false)]
    public async Task ValidatesJsonSyntax(string input, bool expected)
    {
        var result = await Execute("validate", input);
        Assert.Equal(new OperatorBoolean(expected), result["result"]);
    }

    [Theory]
    [InlineData("{\"name\":\"Ada\"}", true)]
    [InlineData("{\"name\":42}", false)]
    [InlineData("{}", false)]
    [InlineData("{", false)]
    public async Task ValidatesAgainstJsonSchema(string input, bool expected)
    {
        const string schema = """{"type":"object","properties":{"name":{"type":"string"}},"required":["name"]}""";
        var result = await Execute("validate", input, schema: schema);
        Assert.Equal(new OperatorBoolean(expected), result["result"]);
    }

    [Theory]
    [InlineData("{\"name\":\"Ada\"}", true)]
    [InlineData("{\"name\":42}", false)]
    public async Task SupportsAcyclicLocalSchemaReferences(string input, bool expected)
    {
        const string schema = """{"$defs":{"a/b":{"type":"string"}},"properties":{"name":{"$ref":"#/$defs/a~1b"}}}""";
        var result = await Execute("validate", input, schema: schema);
        Assert.Equal(new OperatorBoolean(expected), result["result"]);
    }

    [Theory]
    [InlineData("\"Ada\"", true)]
    [InlineData("42", false)]
    public async Task SupportsLocalAnchorReferences(string input, bool expected)
    {
        const string schema = """{"$defs":{"name":{"$anchor":"name","type":"string"}},"$ref":"#name"}""";
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate", input, schema: schema))["result"]);
    }

    [Theory]
    [InlineData("\"A12\"", true)]
    [InlineData("\"B12\"", false)]
    [InlineData("\"A123\"", false)]
    public async Task SupportsFixedWidthSchemaPatterns(string input, bool expected)
    {
        const string schema = """{"type":"string","pattern":"^A[0-9]\\d$"}""";
        Assert.Equal(new OperatorBoolean(expected),
            (await Execute("validate.execution", input, schema: schema))["result"]);
    }

    [Theory]
    [InlineData("^cat$|^dog$", "\"cat\"", true)]
    [InlineData("^cat$|^dog$", "\"dog\"", true)]
    [InlineData("^cat$|^dog$", "\"dogs\"", false)]
    [InlineData("red|blue|green", "\"dark blue\"", true)]
    [InlineData("red|blue|green", "\"yellow\"", false)]
    [InlineData("^cat|dog$", "\"catfish\"", true)]
    [InlineData("^cat|dog$", "\"hotdog\"", true)]
    [InlineData(@"^a\|b$", "\"a|b\"", true)]
    [InlineData("^[a|b]$", "\"|\"", true)]
    [InlineData("a|", "\"anything\"", true)]
    public async Task SupportsFixedWidthAlternation(string pattern, string input, bool expected)
    {
        var schema = JsonSerializer.Serialize(new { pattern });
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate.execution", input, schema: schema))["result"]);
    }

    [Fact]
    public async Task SupportsAlternationInPatternPropertiesWithLocalReferences()
    {
        const string schema = """{"$defs":{"number":{"type":"number"}},"patternProperties":{"^x$|^y$":{"$ref":"#/$defs/number"}},"additionalProperties":false}""";
        Assert.Equal(new OperatorBoolean(true), (await Execute("validate", """{"x":1,"y":2}""", schema: schema))["result"]);
        Assert.Equal(new OperatorBoolean(false), (await Execute("validate", """{"x":1,"y":"bad"}""", schema: schema))["result"]);
        Assert.Equal(new OperatorBoolean(false), (await Execute("validate", """{"z":1}""", schema: schema))["result"]);
    }

    [Fact]
    public async Task FixedWidthAlternationRespectsPatternWorkAndLengthLimits()
    {
        const string schema = """{"pattern":"cat|dog"}""";
        Assert.Equal(new OperatorBoolean(true), (await Execute("validate", "\"dog\"",
            new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 48 }, schema: schema))["result"]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate", "\"dog\"",
            new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 47 }, schema: schema));
        Assert.Equal("operator.resource.limit", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate", "\"dog\"",
            new OperatorBuiltInNodeConfiguration { MaximumRegexPatternCharacters = 6 }, schema: schema));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Theory]
    [InlineData("\"Ada\"", true)]
    [InlineData("\"Ada3\"", false)]
    [InlineData("\"\"", false)]
    public async Task SupportsSingleAnchoredSchemaRepetition(string input, bool expected)
    {
        const string schema = """{"pattern":"^[A-Za-z]+$"}""";
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate", input, schema: schema))["result"]);
    }

    [Theory]
    [InlineData("{\"x-a\":1}", true)]
    [InlineData("{\"x-aaaa\":2}", true)]
    [InlineData("{\"x-\":1}", false)]
    [InlineData("{\"x-aa\":\"bad\"}", false)]
    public async Task SupportsAnchoredRepetitionInPatternProperties(string input, bool expected)
    {
        const string schema = """{"patternProperties":{"^x-a+$":{"type":"number"}},"additionalProperties":false}""";
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate", input, schema: schema))["result"]);
    }

    [Fact]
    public async Task RepetitionCharactersInsideClassesRemainLiterals()
    {
        const string schema = """{"pattern":"^[+?]+$"}""";
        Assert.Equal(new OperatorBoolean(true), (await Execute("validate", "\"+?\"", schema: schema))["result"]);
    }

    [Theory]
    [InlineData(@"^a\|b+$", "\"a|bbb\"")]
    [InlineData("^[a|b]+$", "\"a|b\"")]
    public async Task AllowsRepetitionWithLiteralPipes(string pattern, string input)
    {
        var schema = JsonSerializer.Serialize(new { pattern });
        Assert.Equal(new OperatorBoolean(true), (await Execute("validate", input, schema: schema))["result"]);
    }

    [Theory]
    [InlineData("\"word\"", true)]
    [InlineData("\"sword\"", false)]
    [InlineData("\"word!\"", false)]
    public async Task SupportsWordBoundaryEscapes(string input, bool expected)
    {
        const string schema = """{"pattern":"^\\bword\\b$"}""";
        Assert.Equal(new OperatorBoolean(expected),
            (await Execute("validate", input, schema: schema))["result"]);
    }

    [Theory]
    [InlineData("^a*$", "\"\"", true)]
    [InlineData("^a*$", "\"aaa\"", true)]
    [InlineData("^a?$", "\"\"", true)]
    [InlineData("^a?$", "\"aa\"", false)]
    [InlineData(@"^\^+$", "\"^^\"", true)]
    public async Task SupportsAnchoredOptionalAndRepeatedAtoms(string pattern, string input, bool expected)
    {
        var schema = JsonSerializer.Serialize(new { pattern });
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate", input, schema: schema))["result"]);
    }

    [Theory]
    [InlineData("a+", "\"banana\"", true)]
    [InlineData("a+", "\"xyz\"", false)]
    [InlineData("xy[0-9]+", "\"prefix xy42 suffix\"", true)]
    [InlineData("xy[0-9]+", "\"xy\"", false)]
    [InlineData("x*", "\"\"", true)]
    [InlineData("ab?", "\"a\"", true)]
    [InlineData(@"[+?]+", "\"?\"", true)]
    public async Task SupportsUnanchoredTerminalRepetition(string pattern, string input, bool expected)
    {
        var schema = JsonSerializer.Serialize(new { pattern });
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate.execution", input, schema: schema))["result"]);
    }

    [Fact]
    public async Task SupportsUnanchoredTerminalRepetitionInPatternProperties()
    {
        const string schema = """{"patternProperties":{"x[0-9]+":{"type":"number"}},"additionalProperties":false}""";
        Assert.Equal(new OperatorBoolean(true), (await Execute("validate", """{"prefix-x42":1}""", schema: schema))["result"]);
        Assert.Equal(new OperatorBoolean(false), (await Execute("validate", """{"prefix-x42":"bad"}""", schema: schema))["result"]);
        Assert.Equal(new OperatorBoolean(false), (await Execute("validate", """{"prefix-x":1}""", schema: schema))["result"]);
    }

    [Fact]
    public async Task UnanchoredTerminalRepetitionRespectsExactWorkLimit()
    {
        const string schema = """{"pattern":"a+"}""";
        const string input = "\"aaa\"";
        Assert.Equal(new OperatorBoolean(true), (await Execute("validate", input,
            new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 18 }, schema: schema))["result"]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate", input,
            new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 17 }, schema: schema));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Theory]
    [InlineData("a+b", "\"xxaaabyy\"", true)]
    [InlineData("a+b", "\"xxaaayy\"", false)]
    [InlineData("a+$", "\"banana\"", true)]
    [InlineData("a+$", "\"banana!\"", false)]
    [InlineData("a{2,3}b", "\"xaaab\"", true)]
    [InlineData("a{2,3}b", "\"xab\"", false)]
    [InlineData("a{2,}b", "\"xaaaab\"", true)]
    [InlineData(@"[+?]+!", "\"xx+?!\"", true)]
    [InlineData("a?b", "\"b\"", true)]
    public async Task SupportsUnanchoredRepetitionBeforeSuffix(string pattern, string input, bool expected)
    {
        var schema = JsonSerializer.Serialize(new { pattern });
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate.execution", input, schema: schema))["result"]);
    }

    [Fact]
    public async Task SupportsNestedUnanchoredRepetitionAndPatternProperties()
    {
        const string schema = """{"patternProperties":{"x[0-9]+z":{"pattern":"a+b"}},"additionalProperties":false}""";
        Assert.Equal(new OperatorBoolean(true), (await Execute("validate", """{"prefix-x42z":"aab"}""", schema: schema))["result"]);
        Assert.Equal(new OperatorBoolean(false), (await Execute("validate", """{"prefix-x42z":"aaa"}""", schema: schema))["result"]);
        Assert.Equal(new OperatorBoolean(false), (await Execute("validate", """{"prefix-x42":"aab"}""", schema: schema))["result"]);
    }

    [Fact]
    public async Task UnanchoredRepetitionBeforeSuffixRespectsExactQuadraticWorkLimit()
    {
        const string schema = """{"pattern":"a+b"}""";
        const string input = "\"aaab\"";
        Assert.Equal(new OperatorBoolean(true), (await Execute("validate", input,
            new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 196 }, schema: schema))["result"]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate", input,
            new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 195 }, schema: schema));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Theory]
    [InlineData("^a{2}$", "\"aa\"", true)]
    [InlineData("^a{2}$", "\"a\"", false)]
    [InlineData("^a{1,3}$", "\"aaa\"", true)]
    [InlineData("^a{1,3}$", "\"aaaa\"", false)]
    [InlineData("^a{2,}$", "\"aaaa\"", true)]
    [InlineData("^a{0}$", "\"\"", true)]
    [InlineData("^[{+}]{2}$", "\"{}\"", true)]
    [InlineData(@"^\{{2}$", "\"{{\"", true)]
    public async Task SupportsSingleAnchoredCountedRepetition(string pattern, string input, bool expected)
    {
        var schema = JsonSerializer.Serialize(new { pattern });
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate.execution", input, schema: schema))["result"]);
    }

    [Theory]
    [InlineData("a{2}", "\"baaac\"", true)]
    [InlineData("a{2}", "\"bac\"", false)]
    [InlineData("x{2,3}", "\"prefixxxxsuffix\"", true)]
    [InlineData("x{2,}", "\"xxxx\"", true)]
    [InlineData("a{2}", "\"b a c\"", false)]
    public async Task SupportsTerminalCountedRepetitionWithoutAnchor(string pattern, string input, bool expected)
    {
        var schema = JsonSerializer.Serialize(new { pattern });
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate", input, schema: schema))["result"]);
    }

    [Fact]
    public async Task CountedPatternPropertiesAndWorkLimitsAreEnforced()
    {
        const string schema = """{"patternProperties":{"^x{2,3}$":{"type":"number"}},"additionalProperties":false}""";
        Assert.Equal(new OperatorBoolean(true), (await Execute("validate", """{"xxx":1}""", schema: schema))["result"]);
        Assert.Equal(new OperatorBoolean(false), (await Execute("validate", """{"xxxx":1}""", schema: schema))["result"]);

        const string simpleSchema = """{"pattern":"^a{2}$"}""";
        Assert.Equal(new OperatorBoolean(true), (await Execute("validate", "\"aa\"",
            new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 35 }, schema: simpleSchema))["result"]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate", "\"aa\"",
            new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 34 }, schema: simpleSchema));
        Assert.Equal("operator.resource.limit", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate", "\"aa\"",
            schema: """{"pattern":"^a{1000001}$"}"""));
        Assert.Equal("operator.resource.limit", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate", "\"aa\"",
            schema: """{"pattern":"^a{999999999999999999999}$"}"""));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Fact]
    public async Task CountedRepetitionUsesConfiguredTextLimit()
    {
        var settings = new OperatorBuiltInNodeConfiguration
        {
            MaximumTextCharacters = 5000,
            MaximumTemplateOutputCharacters = 5000
        };
        Assert.Equal(new OperatorBoolean(false), (await Execute("validate", "\"a\"", settings,
            schema: """{"pattern":"^a{5000}$"}"""))["result"]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate", "\"a\"", settings,
            schema: """{"pattern":"^a{0,5001}$"}"""));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Fact]
    public async Task AnchoredRepetitionRespectsExactPatternWorkLimit()
    {
        const string schema = """{"pattern":"^a+$"}""";
        const string input = "\"aaa\"";
        Assert.Equal(new OperatorBoolean(true), (await Execute("validate", input,
            new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 30 }, schema: schema))["result"]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate", input,
            new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 29 }, schema: schema));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Theory]
    [InlineData("{\"x-a\":1}", true)]
    [InlineData("{\"x-a\":\"no\"}", false)]
    [InlineData("{\"other\":1}", false)]
    public async Task SupportsPatternPropertiesWithReferencesAndAdditionalProperties(string input, bool expected)
    {
        const string schema = """{"$defs":{"number":{"type":"number"}},"patternProperties":{"^x-":{"$ref":"#/$defs/number"}},"additionalProperties":false}""";
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate", input, schema: schema))["result"]);
    }

    [Theory]
    [InlineData("{\"value\":1}", true)]
    [InlineData("{\"value\":\"no\"}", false)]
    public async Task ResolvesPointersIntoPatternPropertySchemas(string input, bool expected)
    {
        const string schema = """{"$defs":{"target":{"patternProperties":{"^x/":{"type":"number"}}}},"properties":{"value":{"$ref":"#/$defs/target/patternProperties/^x~1"}}}""";
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate", input, schema: schema))["result"]);
    }

    [Fact]
    public async Task SchemaPatternsRespectWorkAndLengthLimits()
    {
        const string schema = """{"pattern":"^abc"}""";
        const string input = "\"abcdefghijklmnop\"";
        Assert.Equal(new OperatorBoolean(true), (await Execute("validate", input,
            new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 95 }, schema: schema))["result"]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate",
            input, new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 94 }, schema: schema));
        Assert.Equal("operator.resource.limit", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate", "\"abc\"",
            new OperatorBuiltInNodeConfiguration { MaximumRegexPatternCharacters = 2 }, schema: schema));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Fact]
    public async Task PatternPropertySubschemasRespectUniqueItemsWorkLimit()
    {
        const string schema = """{"patternProperties":{"x":{"uniqueItems":true}}}""";
        const string input = """{"x":[1,1]}""";
        Assert.Equal(new OperatorBoolean(false), (await Execute("validate", input, schema: schema))["result"]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate", input,
            new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 100 }, schema: schema));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Fact]
    public async Task LocalReferenceExpansionRespectsWorkLimit()
    {
        const string schema = """{"$defs":{"value":{"type":"string"},"twice":{"allOf":[{"$ref":"#/$defs/value"},{"$ref":"#/$defs/value"}]}},"$ref":"#/$defs/twice"}""";
        Assert.Equal(new OperatorBoolean(true), (await Execute("validate", "\"ok\"", schema: schema))["result"]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(
            "validate", "\"ok\"", new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 125 }, schema: schema));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Theory]
    [InlineData("{\"type\":42}", "operator.json.schema.invalid")]
    [InlineData("{", "operator.json.schema.invalid")]
    [InlineData("{\"$ref\":\"https://example.test/schema\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"$ref\":\"#\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"$ref\":\"#/$defs/missing\"}", "operator.json.schema.invalid")]
    [InlineData("{\"$ref\":\"#anchor\"}", "operator.json.schema.invalid")]
    [InlineData("{\"$defs\":{\"x\":{\"$anchor\":\"same\"},\"y\":{\"$anchor\":\"same\"}}}", "operator.json.schema.invalid")]
    [InlineData("{\"$anchor\":\"self\",\"$ref\":\"#self\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"$dynamicAnchor\":\"node\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"$defs\":{\"x\":{\"$ref\":\"#/$defs/x\"}},\"$ref\":\"#/$defs/x\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"$defs\":{\"x\":{\"$id\":\"nested\"}}}", "operator.json.schema.unsupported")]
    [InlineData("{\"properties\":{\"x\":{\"pattern\":\"a+b+\"}}}", "operator.json.schema.unsupported")]
    [InlineData("{\"contentSchema\":{\"pattern\":\"a+b+\"}}", "operator.json.schema.unsupported")]
    [InlineData("{\"patternProperties\":{\"^(a|aa)+$\":true}}", "operator.json.schema.unsupported")]
    [InlineData("{\"patternProperties\":{\"x\":{\"pattern\":\"a+b+\"}}}", "operator.json.schema.unsupported")]
    [InlineData("{\"pattern\":\"(a|aa)\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"pattern\":\"a|b+\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"pattern\":\"a+|b\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"pattern\":\"a|b{2}\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"pattern\":\"a+?\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"pattern\":\"^a{2}b+\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"pattern\":\"^a{3,2}$\"}", "operator.json.schema.invalid")]
    [InlineData("{\"pattern\":\"^a{,2}$\"}", "operator.json.schema.invalid")]
    [InlineData("{\"pattern\":\"^a{2,3,4}$\"}", "operator.json.schema.invalid")]
    [InlineData("{\"pattern\":\"^a{2$\"}", "operator.json.schema.invalid")]
    [InlineData("{\"pattern\":\"^a*a+$\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"pattern\":\"^.*a+$\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"pattern\":\"^a+?$\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"pattern\":\"^+\"}", "operator.json.schema.invalid")]
    [InlineData("{\"pattern\":\"\\\\1\"}", "operator.json.schema.unsupported")]
    [InlineData("{\"pattern\":\"[a\"}", "operator.json.schema.invalid")]
    [InlineData("{\"type\":\"string\",\"type\":\"number\"}", "operator.json.schema.invalid")]
    [InlineData("{\"$schema\":\"http://json-schema.org/draft-07/schema#\"}", "operator.json.schema.unsupported")]
    public async Task InvalidOrUnsupportedSchemasFailExplicitly(string schema, string code)
    {
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate", "{}", schema: schema));
        Assert.Equal(code, error.Code);
    }

    [Fact]
    public async Task SchemaKeywordsDoNotRejectPropertyNamesAndWorkBudgetIsEnforced()
    {
        const string schema = """{"properties":{"pattern":{"type":"string"}}}""";
        var result = await Execute("validate", """{"pattern":"a"}""", schema: schema);
        Assert.Equal(new OperatorBoolean(true), result["result"]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(
            "validate", """{"pattern":"a"}""",
            new OperatorBuiltInNodeConfiguration { MaximumJsonSchemaEvaluations = 2 }, schema: schema));
        Assert.Equal("operator.resource.limit", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(
            "validate", "{\"x\":1,\"x\":2}", schema: "{}"));
        Assert.Equal("operator.json.invalid", error.Code);
    }

    [Fact]
    public async Task ParsesStructuredValuesAndUsesMatchingOutputPorts()
    {
        var result = await Execute("parse", "{\"id\":1,\"values\":[\"text\",false,{\"x\":2.5}]}");
        var value = Assert.IsType<OperatorObject>(result["object"]);
        Assert.Equal(new OperatorNumber(1), value.Values["id"]);
        var values = Assert.IsType<OperatorList>(value.Values["values"]);
        Assert.Equal(new OperatorText("text"), values.Values[0]);
        Assert.Equal(new OperatorBoolean(false), values.Values[1]);
        Assert.Equal(new OperatorNumber(2.5m), Assert.IsType<OperatorObject>(values.Values[2]).Values["x"]);
        Assert.IsType<OperatorList>((await Execute("parse", "[]"))["list"]);
        Assert.Equal(new OperatorText("value"), (await Execute("parse", "\"value\""))["text"]);
        Assert.Equal(new OperatorNumber(1.25m), (await Execute("parse", "1.25"))["number"]);
        Assert.Equal(new OperatorNumber(0.0000000000000000000000000001m), (await Execute("parse", "1e-28"))["number"]);
        Assert.Equal(new OperatorBoolean(true), (await Execute("parse", "true"))["boolean"]);
    }

    [Theory]
    [InlineData("null", "operator.json.unsupported")]
    [InlineData("[null]", "operator.json.unsupported")]
    [InlineData("{\"x\":1,\"x\":2}", "operator.json.duplicate")]
    [InlineData("1e-100", "operator.json.number")]
    [InlineData("0.12345678901234567890123456789", "operator.json.number")]
    [InlineData("\"\\uD800\"", "operator.json.invalid")]
    [InlineData("{\"\\uD800\":1}", "operator.json.invalid")]
    [InlineData("{", "operator.json.invalid")]
    public async Task ParsingRejectsUnrepresentableOrInvalidValues(string input, string code)
    {
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("parse", input));
        Assert.Equal(code, error.Code);
    }

    [Fact]
    public async Task FormattingPreservesDocumentSemantics()
    {
        const string input = "{\"a\": [1, null, \"é\"], \"b\": {\"c\": true}}";
        var compact = Assert.IsType<OperatorText>((await Execute("minify", input))["result"]).Value;
        var pretty = Assert.IsType<OperatorText>((await Execute("beautify", compact))["result"]).Value;
        Assert.Contains('\n', pretty);
        Assert.DoesNotContain('\n', compact);
        Assert.True(JsonElement.DeepEquals(JsonDocument.Parse(input).RootElement, JsonDocument.Parse(pretty).RootElement));
        await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("minify", "{"));
    }

    [Fact]
    public async Task DepthAndValueLimitsAreEnforced()
    {
        var depthSettings = new OperatorBuiltInNodeConfiguration { MaximumStructuredDataDepth = 2 };
        Assert.Equal(new OperatorBoolean(true), (await Execute("validate", "{\"x\":[]}", depthSettings))["result"]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate", "{\"x\":[[]]}", depthSettings));
        Assert.Equal("operator.resource.limit", error.Code);

        var itemSettings = new OperatorBuiltInNodeConfiguration
        {
            MaximumListItems = 2,
            MaximumGeneratorItems = 2,
            MaximumRegexItems = 2,
            MaximumTemplateValues = 2,
            MaximumTemplateExpansions = 2,
            MaximumCalculationVariables = 2
        };
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("parse", "[1,2]", itemSettings));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Fact]
    public async Task FormattingEnforcesOutputLimit()
    {
        var settings = new OperatorBuiltInNodeConfiguration
        {
            MaximumTextCharacters = 8,
            MaximumRandomTextLength = 8,
            DefaultRandomTextLength = 8,
            MaximumAlphabetCharacters = 8,
            MaximumRegexPatternCharacters = 8,
            MaximumTemplateOutputCharacters = 8,
            MaximumCounterPaddingCharacters = 8,
            MaximumDateTimeFormatCharacters = 8,
            MaximumCalculationExpressionCharacters = 8,
            MaximumStructuredDataDepth = 8
        };
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("beautify", "{\"a\":1}", settings));
        Assert.Equal("operator.resource.limit", error.Code);
        Assert.Equal(new OperatorText("\"\\u00E9\""), (await Execute("minify", "\"é\"", settings))["result"]);
    }

    [Fact]
    public async Task ExecutionStageVariantAndCancellationWork()
    {
        var result = await Execute("parse.execution", "{\"x\":1}");
        Assert.IsType<OperatorObject>(result["object"]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Execute("parse", "{}", cancellationToken: cancellation.Token));
    }

    private static async Task<ImmutableDictionary<string, OperatorValue>> Execute(
        string operation, string input, Option<OperatorBuiltInNodeConfiguration> configuration = default,
        CancellationToken cancellationToken = default, Option<string> schema = default)
    {
        var key = schema.Match(() => false, _ => true) ? "operator.transform.validate-json-schema"
            + (operation.EndsWith(".execution", StringComparison.Ordinal) ? ".execution" : "") : operation.EndsWith(".execution", StringComparison.Ordinal)
            ? $"operator.transform.{operation[..^".execution".Length]}-json.execution"
            : $"operator.transform.{operation}-json";
        var executor = OperatorJsonNodeExecutors.CreateAll(configuration.GetOrElse(new OperatorBuiltInNodeConfiguration()))
            .Single(item => item.Capability.Reference.Key == key);
        var id = Guid.NewGuid();
        var inputs = ImmutableDictionary<string, OperatorValue>.Empty.Add("value", new OperatorText(input));
        schema.ForEach(value => inputs = inputs.Add("schema", new OperatorText(value)));
        var execution = new OperatorNodeExecution(
            new OperatorNodeAddress([], id), new OperatorExecutionNode(id, "test", executor.Capability.Reference),
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "test", DateTimeOffset.UtcNow),
            inputs, "test");
        var result = await executor.ExecuteAsync(execution, cancellationToken);
        return result.Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
    }
}
