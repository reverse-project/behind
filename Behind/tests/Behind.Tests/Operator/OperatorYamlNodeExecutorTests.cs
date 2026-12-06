using System.Collections.Immutable;
using Behind.Common;
using Behind.Operator.Common;

namespace Behind.Tests.Operator;

public sealed class OperatorYamlNodeExecutorTests
{
    [Theory]
    [InlineData("name: value\nitems:\n  - 1\n  - true\n", true)]
    [InlineData("---\nfirst: true\n---\nsecond: false\n", true)]
    [InlineData("value: [1, 2\n", false)]
    [InlineData("key: one\nkey: two\n", false)]
    [InlineData("", true)]
    public async Task ValidatesYamlSyntax(string input, bool expected)
    {
        var result = await Execute("validate", input);
        Assert.Equal(new OperatorBoolean(expected), result["result"]);
    }

    [Fact]
    public async Task ParsesYamlObjectsListsAndScalarTypes()
    {
        var result = await Execute("parse", "enabled: true\ncount: 12\nname: sample\nvalues: [1.25, false]\n");
        var value = Assert.IsType<OperatorObject>(result["object"]);
        Assert.Equal(new OperatorBoolean(true), value.Values["enabled"]);
        Assert.Equal(new OperatorNumber(12), value.Values["count"]);
        Assert.Equal(new OperatorText("sample"), value.Values["name"]);
        var values = Assert.IsType<OperatorList>(value.Values["values"]);
        Assert.Equal(new OperatorNumber(1.25m), values.Values[0]);
        Assert.Equal(new OperatorBoolean(false), values.Values[1]);
        Assert.Equal(new OperatorText("text"), (await Execute("parse", "\"text\""))["text"]);
        Assert.Equal(new OperatorText("null"), (await Execute("parse", "!!str null"))["text"]);
        Assert.Equal(new OperatorNumber(16), (await Execute("parse", "0x10"))["number"]);
        Assert.Equal(new OperatorNumber(1.25m), (await Execute("parse", "+1.25"))["number"]);
        Assert.Equal(new OperatorBoolean(false), (await Execute("parse", "FALSE"))["boolean"]);
        Assert.Equal(new OperatorText("value"), Assert.IsType<OperatorObject>(
            (await Execute("parse", "\"<<\": value\n"))["object"]).Values["<<"]);
    }

    [Fact]
    public async Task ParsesAliasesAndRejectsCyclesWithoutExpandingUnboundedly()
    {
        const string input = "defaults: &defaults\n  enabled: true\nsettings: *defaults\n";
        var value = Assert.IsType<OperatorObject>((await Execute("parse", input))["object"]);
        Assert.Equal(value.Values["defaults"], value.Values["settings"]);

        var exception = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("parse", "loop: &loop [*loop]\n"));
        Assert.Equal("operator.yaml.cycle", exception.Code);

        var depthSettings = Configuration() with { MaximumStructuredDataDepth = 3 };
        exception = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("parse", "base: &base [[1]]\ncopy: [[*base]]\n", depthSettings));
        Assert.Equal("operator.resource.limit", exception.Code);
    }

    [Theory]
    [InlineData("null", "operator.yaml.unsupported")]
    [InlineData("value: null\n", "operator.yaml.unsupported")]
    [InlineData("value:\n", "operator.yaml.unsupported")]
    [InlineData("value: 1e-100\n", "operator.yaml.number")]
    [InlineData("value: !!binary SGVsbG8=\n", "operator.yaml.tag")]
    [InlineData("value: !custom [one]\n", "operator.yaml.tag")]
    [InlineData("value: [1]\nvalue: [2]\n", "operator.yaml.duplicate")]
    [InlineData("<<: {source: value}\n", "operator.yaml.merge")]
    public async Task RejectsYamlValuesThatCannotBeRepresented(string input, string code)
    {
        var exception = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("parse", input));
        Assert.Equal(code, exception.Code);
    }

    [Fact]
    public async Task RejectsOversizedHexadecimalInteger()
    {
        var exception = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("parse", "0x" + new string('f', 100_000)));
        Assert.Equal("operator.yaml.number", exception.Code);
    }

    [Fact]
    public async Task FormatsYamlAndPreservesAliases()
    {
        const string input = "defaults: &defaults\n  enabled: true\nsettings: *defaults\n";
        var compact = Assert.IsType<OperatorText>((await Execute("minify", input))["result"]).Value;
        var pretty = Assert.IsType<OperatorText>((await Execute("beautify", compact))["result"]).Value;
        Assert.Contains('&', compact);
        Assert.Contains('*', compact);
        Assert.Contains('\n', pretty);
        var value = Assert.IsType<OperatorObject>((await Execute("parse", pretty))["object"]);
        Assert.Equal(value.Values["defaults"], value.Values["settings"]);

        var cycle = await Execute("minify", "loop: &loop [*loop]\n");
        Assert.Contains("*loop", Assert.IsType<OperatorText>(cycle["result"]).Value);
    }

    [Fact]
    public async Task FormattingPreservesQuotedScalarTypes()
    {
        const string input = "yes: \"true\"\nnumber: \"42\"\nempty: \"null\"\n";
        var compact = Assert.IsType<OperatorText>((await Execute("minify", input))["result"]).Value;
        var pretty = Assert.IsType<OperatorText>((await Execute("beautify", compact))["result"]).Value;
        var values = Assert.IsType<OperatorObject>((await Execute("parse", pretty))["object"]).Values;
        Assert.Equal(new OperatorText("true"), values["yes"]);
        Assert.Equal(new OperatorText("42"), values["number"]);
        Assert.Equal(new OperatorText("null"), values["empty"]);
    }

    [Fact]
    public async Task AppliesDepthItemAndTextLimits()
    {
        var depthSettings = Configuration() with { MaximumStructuredDataDepth = 1 };
        var exception = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("parse", "outer:\n  inner: true\n", depthSettings));
        Assert.Equal("operator.resource.limit", exception.Code);

        var itemSettings = Configuration(maximumListItems: 2);
        Assert.IsType<OperatorObject>((await Execute("parse", "a: b\n", itemSettings))["object"]);
        exception = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("parse", "[1, 2]\n", itemSettings));
        Assert.Equal("operator.resource.limit", exception.Code);

        var aliasSettings = Configuration(maximumListItems: 12);
        exception = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("parse", "base: &base [1, 2, 3]\ncopies: [*base, *base, *base]\n", aliasSettings));
        Assert.Equal("operator.resource.limit", exception.Code);

        var textSettings = Configuration() with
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
        exception = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("validate", "123456789", textSettings));
        Assert.Equal("operator.resource.limit", exception.Code);
        exception = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("beautify", "a: [b,c]", textSettings));
        Assert.Equal("operator.resource.limit", exception.Code);
    }

    [Fact]
    public async Task RejectsMultipleDocumentsForParsingAndHonorsExecutionStageAndCancellation()
    {
        var exception = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("parse", "---\none\n---\ntwo\n"));
        Assert.Equal("operator.yaml.document", exception.Code);

        Assert.Equal(new OperatorNumber(1), (await Execute("parse.execution", "1"))["number"]);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Execute("validate", "true", cancellationToken: cancellation.Token));
    }

    private static OperatorBuiltInNodeConfiguration Configuration(int maximumListItems = 10_000) => new()
    {
        MaximumListItems = maximumListItems,
        MaximumGeneratorItems = Math.Min(1_000, maximumListItems),
        MaximumRegexItems = Math.Min(10_000, maximumListItems),
        MaximumTemplateValues = Math.Min(1_000, maximumListItems),
        MaximumTemplateExpansions = Math.Min(1_000, maximumListItems),
        MaximumCalculationVariables = Math.Min(256, maximumListItems)
    };

    private static async Task<ImmutableDictionary<string, OperatorValue>> Execute(
        string operation,
        string input,
        Option<OperatorBuiltInNodeConfiguration> configuration = default,
        CancellationToken cancellationToken = default)
    {
        var key = operation.EndsWith(".execution", StringComparison.Ordinal)
            ? $"operator.transform.{operation[..^".execution".Length]}-yaml.execution"
            : $"operator.transform.{operation}-yaml";
        var executor = OperatorYamlNodeExecutors.CreateAll(
                configuration.GetOrElse(new OperatorBuiltInNodeConfiguration()))
            .Single(item => item.Capability.Reference.Key == key);
        var id = Guid.NewGuid();
        var execution = new OperatorNodeExecution(
            new OperatorNodeAddress([], id),
            new OperatorExecutionNode(id, "test", executor.Capability.Reference),
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "test", DateTimeOffset.UtcNow),
            ImmutableDictionary<string, OperatorValue>.Empty.Add("value", new OperatorText(input)),
            "test");
        var result = await executor.ExecuteAsync(execution, cancellationToken);
        return result.Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
    }
}
