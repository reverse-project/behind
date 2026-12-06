using System.Collections.Immutable;
using Behind.Operator.Common;

namespace Behind.Tests.Operator;

public sealed class OperatorTabularNodeExecutorTests
{
    [Theory]
    [InlineData("csv", "a,\"b,c\",\"d\"\"e\",\r\nx,\"line1\r\nline2\",z,\n", "b,c")]
    [InlineData("tsv", "a\t\"b\tc\"\t\"d\"\"e\"\t\r\nx\t\"line1\r\nline2\"\tz\t\n", "b\tc")]
    public async Task DelimitedParsingPreservesQuotedDelimitersNewlinesEscapesAndEmptyFields(
        string format, string text, string secondField)
    {
        var result = await Execute(format, Inputs(("value", new OperatorText(text))));
        Assert.Equal(2, result.Values.Length);
        Assert.Equal(new[] { "a", secondField, "d\"e", "" }, Texts(result.Values[0]));
        Assert.Equal(new[] { "x", "line1\r\nline2", "z", "" }, Texts(result.Values[1]));
    }

    [Theory]
    [InlineData("csv", ",")]
    [InlineData("tsv", "\t")]
    public async Task DelimitedParsingPreservesEscapesAcrossReaderBuffers(string format, string delimiter)
    {
        var value = new string('a', 4093);
        var result = await Execute(format, Inputs(("value",
            new OperatorText("\"" + value + "\"\"x\"" + delimiter + "end"))));
        Assert.Equal(new[] { value + "\"x", "end" }, Texts(Assert.Single(result.Values)));
    }

    [Theory]
    [InlineData("\"\"\"\"", "\"")]
    [InlineData("\"\"\"\"\"\"", "\"\"")]
    [InlineData("\",,,\"", ",,,")]
    public async Task QuotedFieldsPreserveEscapedQuotesAndDelimiters(string input, string expected)
    {
        var result = await Execute("csv", Inputs(("value", new OperatorText(input))));
        Assert.Equal(new[] { expected }, Texts(Assert.Single(result.Values)));
    }

    [Theory]
    [InlineData("csv", "a,b\r1,2\r", ",")]
    [InlineData("tsv", "a\tb\r1\t2\r", "\t")]
    public async Task HeadersAndExplicitColumnsProduceTextValuedObjects(
        string format, string text, string delimiter)
    {
        var header = await Execute(format, Inputs(
            ("value", new OperatorText("\uFEFF" + text)),
            ("header", new OperatorBoolean(true))));
        var row = Assert.IsType<OperatorObject>(Assert.Single(header.Values));
        Assert.Equal(new OperatorText("1"), row.Values["a"]);
        Assert.Equal(new OperatorText("2"), row.Values["b"]);

        var named = await Execute(format, Inputs(
            ("value", new OperatorText("001" + delimiter + "true")),
            ("columns", new OperatorTextList(["id", "flag"]))));
        var namedRow = Assert.IsType<OperatorObject>(Assert.Single(named.Values));
        Assert.Equal(new OperatorText("001"), namedRow.Values["id"]);
        Assert.Equal(new OperatorText("true"), namedRow.Values["flag"]);
    }

    [Theory]
    [InlineData("", 0)]
    [InlineData("\uFEFF", 0)]
    [InlineData("\"\"", 1)]
    [InlineData("\n", 1)]
    [InlineData("\n\n", 2)]
    [InlineData(",", 1)]
    public async Task EmptyInputsBlankRecordsAndTrailingEmptyFieldsAreDistinct(string text, int count)
    {
        var result = await Execute("csv", Inputs(("value", new OperatorText(text))));
        Assert.Equal(count, result.Values.Length);
        if (count > 0)
        {
            Assert.Equal(text == "," ? new[] { "", "" } : new[] { "" }, Texts(result.Values[0]));
        }
    }

    [Theory]
    [InlineData("\"unterminated", "operator.tabular.quote")]
    [InlineData("\"", "operator.tabular.quote")]
    [InlineData("\"\"\"", "operator.tabular.quote")]
    [InlineData("\"a\"\"", "operator.tabular.quote")]
    [InlineData("un\"quoted", "operator.tabular.quote")]
    [InlineData("\"closed\"suffix", "operator.tabular.quote")]
    [InlineData("\"closed\" ", "operator.tabular.quote")]
    [InlineData("a,b\nc", "operator.tabular.row")]
    [InlineData("a\nb,c", "operator.tabular.row")]
    public async Task MalformedDelimitedRecordsFailExplicitly(string text, string code)
    {
        foreach (var format in new[] { "csv", "tsv" })
        {
            var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                Execute(format, Inputs(("value", new OperatorText(
                    format == "tsv" ? text.Replace(',', '\t') : text)))));
            Assert.Equal(code, error.Code);
        }
    }

    [Theory]
    [InlineData("a,a\n1,2")]
    [InlineData(",b\n1,2")]
    [InlineData(" \n1")]
    [InlineData("")]
    public async Task InvalidHeaderNamesAreRejected(string text)
    {
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("csv", Inputs(("value", new OperatorText(text)), ("header", new OperatorBoolean(true)))));
        Assert.Equal("operator.tabular.columns", error.Code);
    }

    [Fact]
    public async Task FixedLengthRecordsUsePerNodeWidthsAndPreserveWhitespace()
    {
        var inputs = Inputs(
            ("value", new OperatorText("ab  001\r\ncd  002\ref  003\n")),
            ("widths", Widths(4, 3)),
            ("columns", new OperatorTextList(["name", "id"])));
        var named = await Execute("fixed-length", inputs);
        Assert.Equal(3, named.Values.Length);
        Assert.Equal(new OperatorText("ab  "), Assert.IsType<OperatorObject>(named.Values[0]).Values["name"]);
        Assert.Equal(new OperatorText("003"), Assert.IsType<OperatorObject>(named.Values[2]).Values["id"]);

        var unnamed = await Execute("fixed-length", inputs.Remove("columns").SetItem("widths", Widths(2, 5)));
        Assert.Equal(new[] { "ab", "  001" }, Texts(unnamed.Values[0]));
        Assert.Empty((await Execute("fixed-length", inputs.SetItem("value", new OperatorText("")))).Values);
    }

    [Fact]
    public async Task FixedLengthRejectsSplitSurrogatePairs()
    {
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("fixed-length", Inputs(
            ("value", new OperatorText("😀")), ("widths", Widths(1, 1)))));
        Assert.Equal("operator.tabular.widths", error.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1.5)]
    [InlineData(2147483648)]
    public async Task FixedWidthsMustBePositiveBoundedIntegers(double width)
    {
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("fixed-length", Inputs(("value", new OperatorText("ab")), ("widths", Widths((decimal)width)))));
        Assert.Equal("operator.tabular.widths", error.Code);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("abc")]
    [InlineData("\n")]
    [InlineData("ab\n\n")]
    public async Task FixedLengthRecordsCannotBeTruncatedPaddedOrSkipped(string text)
    {
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("fixed-length", Inputs(("value", new OperatorText(text)), ("widths", Widths(2)))));
        Assert.Equal("operator.tabular.row", error.Code);
    }

    [Fact]
    public async Task InvalidInputTypesAndInconsistentColumnSettingsFailExplicitly()
    {
        var cases = new[]
        {
            ("csv", Inputs(), "operator.input.missing"),
            ("csv", Inputs(("value", new OperatorNumber(1))), "operator.input.invalid"),
            ("csv", Inputs(("value", new OperatorText("a")), ("header", new OperatorText("true"))), "operator.input.invalid"),
            ("csv", Inputs(("value", new OperatorText("a")), ("columns", new OperatorTextList([]))), "operator.tabular.columns"),
            ("csv", Inputs(("value", new OperatorText("a,b")), ("columns", new OperatorTextList(["a", "a"]))), "operator.tabular.columns"),
            ("csv", Inputs(("value", new OperatorText("a")), ("columns", new OperatorText("a"))), "operator.tabular.columns"),
            ("csv", Inputs(("value", new OperatorText("a,b")), ("columns", new OperatorTextList(["a"]))), "operator.tabular.row"),
            ("csv", Inputs(("value", new OperatorText("a")), ("columns", new OperatorTextList(["a"])),
                ("header", new OperatorBoolean(true))), "operator.tabular.columns"),
            ("fixed-length", Inputs(("value", new OperatorText("ab"))), "operator.tabular.widths"),
            ("fixed-length", Inputs(("value", new OperatorText("ab")), ("widths", new OperatorList([]))), "operator.tabular.widths"),
            ("fixed-length", Inputs(("value", new OperatorText("ab")), ("widths", new OperatorTextList(["2"]))), "operator.tabular.widths"),
            ("fixed-length", Inputs(("value", new OperatorText("ab")), ("widths", new OperatorList([new OperatorText("2")]))),
                "operator.tabular.widths"),
            ("fixed-length", Inputs(("value", new OperatorText("ab")), ("widths", Widths(2)),
                ("columns", new OperatorTextList(["a", "b"]))), "operator.tabular.columns")
        };
        foreach (var (format, inputs, code) in cases)
        {
            var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(format, inputs));
            Assert.Equal(code, error.Code);
        }
    }

    [Fact]
    public async Task CharacterColumnsRowsAndTotalCellBudgetsAreEnforced()
    {
        var settings = new OperatorBuiltInNodeConfiguration
        {
            MaximumListItems = 4,
            MaximumGeneratorItems = 4,
            MaximumRegexItems = 4,
            MaximumTemplateValues = 4,
            MaximumTemplateExpansions = 4,
            MaximumCalculationVariables = 4
        };
        var cases = new[]
        {
            ("csv", Inputs(("value", new OperatorText("a,b,c,d,e")))),
            ("csv", Inputs(("value", new OperatorText("a\nb\nc\nd\ne")))),
            ("csv", Inputs(("value", new OperatorText("a,b\nc,d\ne,f")))),
            ("csv", Inputs(("value", new OperatorText("a,b\nc,d\ne,f")), ("header", new OperatorBoolean(true)))),
            ("csv", Inputs(("value", new OperatorText("a")), ("columns", new OperatorTextList(["a", "b", "c", "d", "e"])))),
            ("fixed-length", Inputs(("value", new OperatorText("abcdef")), ("widths", Widths(1, 1, 1, 1, 1, 1)))),
            ("fixed-length", Inputs(("value", new OperatorText("ab\ncd\nef")), ("widths", Widths(1, 1))))
        };
        foreach (var (format, inputs) in cases)
        {
            var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(format, inputs, settings));
            Assert.Equal("operator.resource.limit", error.Code);
        }

        Assert.Equal(2, (await Execute("csv", Inputs(("value", new OperatorText("a,b\nc,d"))), settings)).Values.Length);
        foreach (var format in new[] { "csv", "tsv", "fixed-length" })
        {
            var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(format, Inputs(
                ("value", new OperatorText(new string('a', settings.MaximumTextCharacters + 1))),
                ("widths", Widths(1))), settings));
            Assert.Equal("operator.resource.limit", error.Code);
        }

        var widthError = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("fixed-length", Inputs(
            ("value", new OperatorText("")), ("widths", Widths(settings.MaximumTextCharacters, 1))), settings));
        Assert.Equal("operator.resource.limit", widthError.Code);
        var namesError = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("csv", Inputs(
            ("value", new OperatorText("a,b")),
            ("columns", new OperatorTextList([new string('a', settings.MaximumTextCharacters), "b"]))), settings));
        Assert.Equal("operator.resource.limit", namesError.Code);
    }

    [Theory]
    [InlineData("csv", ",")]
    [InlineData("tsv", "\t")]
    public async Task DelimitedCellLimitIsCheckedBeforeMaterializingOverBudgetFields(string format, string delimiter)
    {
        var settings = new OperatorBuiltInNodeConfiguration
        {
            MaximumListItems = 4,
            MaximumGeneratorItems = 4,
            MaximumRegexItems = 4,
            MaximumTemplateValues = 4,
            MaximumTemplateExpansions = 4,
            MaximumCalculationVariables = 4
        };
        var atLimit = await Execute(format, Inputs(("value", new OperatorText(
            $"a{delimiter}b\nc{delimiter}\"d{delimiter}e\""))), settings);
        Assert.Equal(new[] { "c", $"d{delimiter}e" }, Texts(atLimit.Values[1]));

        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(format, Inputs(
            ("value", new OperatorText($"a{delimiter}b{delimiter}c\nx{delimiter}bad\"qu\"ote"))), settings));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Theory]
    [InlineData("csv")]
    [InlineData("tsv")]
    [InlineData("fixed-length")]
    public async Task ExecutionStageVariantsMatchCollectionParsingAndHonorCancellation(string format)
    {
        var inputs = Inputs(("value", new OperatorText("ab")), ("widths", Widths(1, 1)));
        var collection = await Execute(format, inputs);
        var execution = await Execute(format + ".execution", inputs);
        Assert.Equal(Texts(collection.Values[0]), Texts(execution.Values[0]));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Execute(format + ".execution", inputs, cancellationToken: cancellation.Token));
    }

    private static OperatorList Widths(params decimal[] widths) =>
        new(widths.Select(width => (OperatorValue)new OperatorNumber(width)).ToImmutableArray());

    private static string[] Texts(OperatorValue row) =>
        Assert.IsType<OperatorList>(row).Values.Select(value => Assert.IsType<OperatorText>(value).Value).ToArray();

    private static ImmutableDictionary<string, OperatorValue> Inputs(params (string Name, OperatorValue Value)[] values) =>
        values.ToImmutableDictionary(value => value.Name, value => value.Value, StringComparer.Ordinal);

    private static async Task<OperatorList> Execute(
        string format,
        ImmutableDictionary<string, OperatorValue> inputs,
        Option<OperatorBuiltInNodeConfiguration> configuration = default,
        CancellationToken cancellationToken = default)
    {
        var executor = OperatorTabularNodeExecutors.CreateAll(configuration.GetOrElse(new OperatorBuiltInNodeConfiguration()))
            .Single(item => item.Capability.Reference.Key == $"operator.transform.parse-{format}");
        var id = Guid.NewGuid();
        var result = await executor.ExecuteAsync(new OperatorNodeExecution(
            new OperatorNodeAddress([], id),
            new OperatorExecutionNode(id, "test", executor.Capability.Reference),
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "test", DateTimeOffset.UtcNow),
            inputs, Guid.NewGuid().ToString("N")), cancellationToken);
        var outputs = result.Match(
            errors => throw new InvalidOperationException(string.Join("; ", errors)),
            value => value);
        return Assert.IsType<OperatorList>(outputs["result"]);
    }
}
