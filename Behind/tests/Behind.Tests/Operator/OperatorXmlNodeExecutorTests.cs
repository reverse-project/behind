using System.Collections.Immutable;
using System.Xml.Linq;
using Behind.Common;
using Behind.Operator.Common;

namespace Behind.Tests.Operator;

public sealed class OperatorXmlNodeExecutorTests
{
    [Theory]
    [InlineData("<root><item/></root>", true)]
    [InlineData("<root>", false)]
    [InlineData("<!DOCTYPE root SYSTEM 'file:///etc/passwd'><root/>", false)]
    [InlineData("<!DOCTYPE root [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><root>&x;</root>", false)]
    public async Task ValidatesSyntaxWithoutResolvingExternalResources(string xml, bool expected)
    {
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate", xml))["result"]);
    }

    [Theory]
    [InlineData("<!DOCTYPE root [<!ELEMENT root (item)><!ELEMENT item (#PCDATA)>]><root><item>ok</item></root>", true)]
    [InlineData("<!DOCTYPE root [<!ELEMENT root (item)><!ELEMENT item EMPTY>]><root/>", false)]
    [InlineData("<root/>", false)]
    [InlineData("<!DOCTYPE root SYSTEM 'https://example.test/a.dtd'><root/>", false)]
    public async Task ValidatesInternalDtd(string xml, bool expected)
    {
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate-dtd", xml))["result"]);
    }

    [Theory]
    [InlineData("<root><item>ok</item></root>", true)]
    [InlineData("<root/>", false)]
    public async Task ValidatesSuppliedDtd(string xml, bool expected)
    {
        const string dtd = "<!ELEMENT root (item)><!ELEMENT item (#PCDATA)>";
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate-dtd", xml, dtd: dtd))["result"]);
    }

    [Fact]
    public async Task SuppliedDtdCanDefineEntitiesUsedInAttributesAndText()
    {
        const string dtd = "<!ELEMENT root (#PCDATA)><!ATTLIST root a CDATA #REQUIRED><!ENTITY x 'value'>";
        Assert.Equal(new OperatorBoolean(true),
            (await Execute("validate-dtd", "<?xml version=\"1.0\"?><root a=\"&x;\">&x;</root>", dtd: dtd))["result"]);
        Assert.Equal(new OperatorBoolean(false),
            (await Execute("validate-dtd", "<root/>", dtd: "]><root/>"))["result"]);
        Assert.Equal(new OperatorBoolean(false),
            (await Execute("validate-dtd", "<!DOCTYPE root [<!ELEMENT root EMPTY>]><root/>", dtd: dtd))["result"]);
        Assert.Equal(new OperatorBoolean(false),
            (await Execute("validate-dtd", "<root/>", dtd: "<!ENTITY % x SYSTEM 'file:///etc/passwd'>%x;"))["result"]);
        Assert.Equal(new OperatorBoolean(true),
            (await Execute("validate-dtd", "<?xml version=\"1.0\" standalone=\"yes\"?><root a=\"&x;\">&x;</root>", dtd: dtd))["result"]);
    }

    [Theory]
    [InlineData("<root><item>ok</item></root>", true, false)]
    [InlineData("<root><item>ok</item></root>", true, true)]
    [InlineData("<root/>", false, false)]
    public async Task ValidatesStandaloneDtdWithConditionalSections(string xml, bool expected, bool executionStage)
    {
        const string dtd = """<?xml encoding="UTF-8"?><!ENTITY % mode "INCLUDE"><![%mode;[<!ELEMENT root (item)><!ELEMENT item (#PCDATA)>]]><![IGNORE[invalid markup]]>""";
        Assert.Equal(new OperatorBoolean(expected),
            (await Execute("validate-standalone-dtd", xml, dtd: dtd, executionStage: executionStage))["result"]);
    }

    [Fact]
    public async Task StandaloneDtdCanContainInternalSubsetTerminatorInEntityValue()
    {
        const string dtd = """<!ELEMENT root (#PCDATA)><!ENTITY value "a]>b">""";
        Assert.Equal(new OperatorBoolean(true),
            (await Execute("validate-standalone-dtd", "<root>&value;</root>", dtd: dtd))["result"]);
    }

    [Fact]
    public async Task StandaloneDtdAcceptsTextPreamble()
    {
        const string dtd = "\uFEFF<?xml encoding=\"UTF-8\"?><!ELEMENT root EMPTY>";
        Assert.Equal(new OperatorBoolean(true),
            (await Execute("validate-standalone-dtd", "<root/>", dtd: dtd))["result"]);
    }

    [Fact]
    public async Task StandaloneDtdCannotResolveOtherEntitiesOrItself()
    {
        const string external = "<!ELEMENT root (#PCDATA)><!ENTITY value SYSTEM 'file:///etc/passwd'>";
        Assert.Equal(new OperatorBoolean(false),
            (await Execute("validate-standalone-dtd", "<root>&value;</root>", dtd: external))["result"]);
        const string recursive = "<!ENTITY % x SYSTEM 'urn:behind:operator:supplied-dtd'>%x;<!ELEMENT root EMPTY>";
        Assert.Equal(new OperatorBoolean(false),
            (await Execute("validate-standalone-dtd", "<root/>", dtd: recursive))["result"]);
    }

    [Theory]
    [InlineData("other.dtd")]
    [InlineData("https://example.invalid/other.dtd")]
    [InlineData("file:///etc/passwd")]
    public async Task StandaloneDtdRejectsExternalParameterEntities(string location)
    {
        var dtd = $"""<!ENTITY % x SYSTEM "{location}">%x;<!ELEMENT root EMPTY>""";
        Assert.Equal(new OperatorBoolean(false),
            (await Execute("validate-standalone-dtd", "<root/>", dtd: dtd))["result"]);
    }

    [Theory]
    [InlineData("UTF-8", true)]
    [InlineData("UTF-16", true)]
    [InlineData("ISO-8859-1", true)]
    [InlineData("US-ASCII", true)]
    [InlineData("not-an-encoding", true)]
    public async Task StandaloneDtdPreservesDecodedTextWithEncodingDeclarations(string encoding, bool expected)
    {
        var dtd = $"""<?xml encoding="{encoding}"?><!ELEMENT root EMPTY><!ENTITY label "é"><!ATTLIST root a (é) #REQUIRED>""";
        Assert.Equal(new OperatorBoolean(expected),
            (await Execute("validate-standalone-dtd", "<root a=\"&label;\"/>", dtd: dtd))["result"]);
    }

    [Fact]
    public async Task StandaloneDtdRejectsDocumentDoctypeAndMissingDtd()
    {
        Assert.Equal(new OperatorBoolean(false), (await Execute("validate-standalone-dtd",
            "<!DOCTYPE root [<!ELEMENT root EMPTY>]><root/>", dtd: "<!ELEMENT root EMPTY>"))["result"]);
        Assert.Equal(new OperatorBoolean(false),
            (await Execute("validate-standalone-dtd", "<root/>", dtd: ""))["result"]);
        var missing = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute("validate-standalone-dtd", "<root/>"));
        Assert.Equal("operator.input.missing", missing.Code);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Execute("validate-standalone-dtd", "<root/>", dtd: "", cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task StandaloneDtdEnforcesCombinedTextLimit()
    {
        const string xml = "<root/>";
        const string declaration = "<!ELEMENT root EMPTY>";
        const string doctype = "<!DOCTYPE root SYSTEM \"urn:behind:operator:supplied-dtd\">";
        var settings = new OperatorBuiltInNodeConfiguration
        {
            MaximumTextCharacters = 5000,
            MaximumTemplateOutputCharacters = 5000
        };
        var filler = 5000 - xml.Length - doctype.Length - declaration.Length - 7;
        var dtd = declaration + "<!--" + new string('a', filler) + "-->";
        Assert.Equal(new OperatorBoolean(true),
            (await Execute("validate-standalone-dtd", xml, dtd: dtd, settings: settings))["result"]);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate-standalone-dtd",
            xml, dtd: dtd + " ", settings: settings));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Theory]
    [InlineData("<root>12</root>", true)]
    [InlineData("<root>wrong</root>", false)]
    [InlineData("<other/>", false)]
    public async Task ValidatesXmlAgainstXsd(string xml, bool expected)
    {
        const string schema = """<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="root" type="xs:int"/></xs:schema>""";
        Assert.Equal(new OperatorBoolean(expected), (await Execute("validate-schema", xml, schema: schema))["result"]);
    }

    [Theory]
    [InlineData("<invalid/>", "operator.xml.schema.invalid")]
    [InlineData("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:include schemaLocation="file:///etc/passwd"/></xs:schema>""", "operator.xml.schema.invalid")]
    [InlineData("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:simpleType name="x"><xs:restriction base="xs:string"><xs:pattern value="(a+)+"/></xs:restriction></xs:simpleType></xs:schema>""", "operator.xml.schema.unsupported")]
    public async Task RejectsInvalidAndUnsafeSchemas(string schema, string code)
    {
        var exception = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate-schema", "<root/>", schema: schema));
        Assert.Equal(code, exception.Code);
    }

    [Theory]
    [InlineData("AB12", true)]
    [InlineData("AB9", true)]
    [InlineData("AB", false)]
    [InlineData("AB12X", false)]
    public async Task ValidatesSafeXsdPatterns(string value, bool expected)
    {
        const string schema = """<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="root"><xs:simpleType><xs:restriction base="xs:string"><xs:pattern value="AB[0-9]+"/></xs:restriction></xs:simpleType></xs:element></xs:schema>""";
        Assert.Equal(new OperatorBoolean(expected),
            (await Execute("validate-schema", $"<root>{value}</root>", schema: schema))["result"]);
    }

    [Theory]
    [InlineData("a+b")]
    [InlineData("a+?")]
    [InlineData("a|b")]
    [InlineData("[a-z-[b]]")]
    public async Task RejectsUnsafeXsdPatterns(string pattern)
    {
        var schema = $"""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:simpleType name="x"><xs:restriction base="xs:string"><xs:pattern value="{pattern}"/></xs:restriction></xs:simpleType></xs:schema>""";
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate-schema", "<root/>", schema: schema));
        Assert.Equal("operator.xml.schema.unsupported", error.Code);
    }

    [Fact]
    public async Task EnforcesXsdPatternLength()
    {
        const string schema = """<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:simpleType name="x"><xs:restriction base="xs:string"><xs:pattern value="abcd"/></xs:restriction></xs:simpleType></xs:schema>""";
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate-schema", "<root/>",
            schema: schema, settings: new OperatorBuiltInNodeConfiguration { MaximumRegexPatternCharacters = 3 }));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    [Fact]
    public async Task ParsesAttributesAndMixedContentInOrder()
    {
        var root = Assert.IsType<OperatorObject>((await Execute("parse", "<r a=\"1\">before<b/>after</r>"))["result"]);
        Assert.Equal(new OperatorText("r"), root.Values["name"]);
        var attribute = Assert.IsType<OperatorObject>(Assert.Single(Assert.IsType<OperatorList>(root.Values["attributes"]).Values));
        Assert.Equal(new OperatorText("1"), attribute.Values["value"]);
        var children = Assert.IsType<OperatorList>(root.Values["children"]).Values;
        Assert.Equal(new OperatorText("before"), children[0]);
        Assert.Equal(new OperatorText("b"), Assert.IsType<OperatorObject>(children[1]).Values["name"]);
        Assert.Equal(new OperatorText("after"), children[2]);
    }

    [Theory]
    [InlineData("minify")]
    [InlineData("beautify")]
    public async Task FormattingPreservesMixedText(string operation)
    {
        const string input = "<root>before <b/> after</root>";
        var result = Assert.IsType<OperatorText>((await Execute(operation, input))["result"]).Value;
        Assert.True(XNode.DeepEquals(XDocument.Parse(input, LoadOptions.PreserveWhitespace),
            XDocument.Parse(result, LoadOptions.PreserveWhitespace)));
    }

    [Fact]
    public async Task MinifyRemovesFormattingWhitespaceButHonorsXmlSpace()
    {
        const string input = "<root>\n  <a/>\n  <b xml:space=\"preserve\"> <c/> </b>\n</root>";
        var result = Assert.IsType<OperatorText>((await Execute("minify", input))["result"]).Value;
        Assert.DoesNotContain('\n', result);
        Assert.Contains("<b xml:space=\"preserve\"> <c /> </b>", result);
    }

    [Fact]
    public async Task EnforcesDepthWorkAndCancellation()
    {
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("parse", "<a><b><c/></b></a>",
            settings: new OperatorBuiltInNodeConfiguration { MaximumStructuredDataDepth = 2 }));
        Assert.Equal("operator.resource.limit", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("validate-schema", "<root/>",
            schema: """<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"/>""",
            settings: new OperatorBuiltInNodeConfiguration { MaximumXmlSchemaEvaluations = 10 }));
        Assert.Equal("operator.resource.limit", error.Code);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Execute("parse", "<root/>",
            cancellationToken: cancellation.Token));
    }

    private static async Task<ImmutableDictionary<string, OperatorValue>> Execute(
        string operation, string value, string? schema = null, string? dtd = null,
        OperatorBuiltInNodeConfiguration? settings = null, CancellationToken cancellationToken = default,
        bool executionStage = false)
    {
        var key = operation switch
        {
            "validate-dtd" => "operator.transform.validate-xml-dtd",
            "validate-standalone-dtd" => "operator.transform.validate-xml-standalone-dtd",
            "validate-schema" => "operator.transform.validate-xml-schema",
            _ => $"operator.transform.{operation}-xml"
        };
        key += executionStage ? ".execution" : "";
        var executor = OperatorXmlNodeExecutors.CreateAll(settings ?? new OperatorBuiltInNodeConfiguration())
            .Single(item => item.Capability.Reference.Key == key);
        var inputs = ImmutableDictionary<string, OperatorValue>.Empty.Add("value", new OperatorText(value));
        if (schema is not null)
        {
            inputs = inputs.Add("schema", new OperatorText(schema));
        }
        if (dtd is not null)
        {
            inputs = inputs.Add("dtd", new OperatorText(dtd));
        }
        var id = Guid.NewGuid();
        var execution = new OperatorNodeExecution(new OperatorNodeAddress([], id),
            new OperatorExecutionNode(id, "test", executor.Capability.Reference),
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "test", DateTimeOffset.UtcNow),
            inputs, "test");
        return (await executor.ExecuteAsync(execution, cancellationToken))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), result => result);
    }
}
