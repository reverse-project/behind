using System.Collections.Immutable;
using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Behind.Common;

namespace Behind.Operator.Common;

public static class OperatorXmlNodeExecutors
{
    public static ImmutableArray<IOperatorNodeExecutor> CreateAll(OperatorBuiltInNodeConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.Validate();
        ImmutableArray<IOperatorNodeExecutor> executors =
        [
            new XmlValidateExecutor(configuration),
            new XmlDtdValidateExecutor(configuration, false),
            new XmlDtdValidateExecutor(configuration, true),
            new XmlSchemaValidateExecutor(configuration),
            new XmlParseExecutor(configuration),
            new XmlFormatExecutor(false, configuration),
            new XmlFormatExecutor(true, configuration)
        ];
        return executors.AddRange(executors.Select(executor => new ExecutionStageNodeExecutor(executor)));
    }
}

internal abstract class XmlExecutor(
    string key, ImmutableArray<OperatorPort> inputs, OperatorDataType output,
    OperatorBuiltInNodeConfiguration configuration)
    : BuiltInExecutor(key, key, OperatorNodeKind.Transformer, OperatorStage.DataCollection,
        inputs, output, configuration, OperatorRetrySafety.Idempotent)
{
    protected XmlReaderSettings Settings(DtdProcessing dtd = DtdProcessing.Parse) => new()
    {
        DtdProcessing = dtd,
        XmlResolver = new RejectExternalXmlResolver(),
        MaxCharactersInDocument = Configuration.MaximumTextCharacters,
        MaxCharactersFromEntities = Configuration.MaximumTextCharacters
    };

    protected XDocument Read(string text, XmlReaderSettings settings, CancellationToken cancellationToken)
        => Read(text, () => settings, cancellationToken);

    protected XDocument Read(string text, Func<XmlReaderSettings> createSettings, CancellationToken cancellationToken)
    {
        CheckTextLength(text, "XML");
        try
        {
            using (var input = new StringReader(text))
            using (var reader = XmlReader.Create(input, createSettings()))
            {
                var count = 0;
                while (reader.Read())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (reader.NodeType == XmlNodeType.Element && reader.Depth >= Configuration.MaximumStructuredDataDepth
                        || ++count > Configuration.MaximumListItems
                        || reader.AttributeCount > Configuration.MaximumListItems - count)
                    {
                        throw Error("operator.resource.limit", "XML exceeds the configured depth or item limit.");
                    }

                    count += reader.AttributeCount;
                }
            }

            using var documentInput = new StringReader(text);
            using var documentReader = XmlReader.Create(documentInput, createSettings());
            var document = XDocument.Load(documentReader, LoadOptions.PreserveWhitespace);
            cancellationToken.ThrowIfCancellationRequested();
            return document;
        }
        catch (XmlException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw Error("operator.xml.invalid", "The XML document is invalid or uses external resources.");
        }
        catch (XmlSchemaException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw Error("operator.xml.invalid", "The XML document is invalid or uses external resources.");
        }
    }
}

internal sealed class SuppliedDtdXmlResolver(string dtd, CancellationToken cancellationToken) : XmlResolver
{
    public const string SystemId = "urn:behind:operator:supplied-dtd";
    private bool _served;

    public override ICredentials? Credentials { set { } }
    public override bool SupportsType(Uri absoluteUri, Type? type) => type == typeof(TextReader);

    public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_served && absoluteUri.AbsoluteUri == SystemId)
        {
            _served = true;
            return new DtdTextReader(dtd.StartsWith('\uFEFF') ? dtd[1..] : dtd, cancellationToken);
        }
        throw new XmlException("External XML resources are not supported.");
    }
}

internal sealed class DtdTextReader(string text, CancellationToken cancellationToken) : StringReader(text)
{
    public override int Read(char[] buffer, int index, int count)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return base.Read(buffer, index, count);
    }

    public override int Read(Span<char> buffer)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return base.Read(buffer);
    }
}

internal sealed class RejectExternalXmlResolver : XmlResolver
{
    public override ICredentials? Credentials { set { } }

    public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn) =>
        throw new XmlException("External XML resources are not supported.");
}

internal sealed class XmlValidateExecutor(OperatorBuiltInNodeConfiguration configuration) : XmlExecutor(
    "operator.transform.validate-xml", [Input("value", OperatorDataType.Text)], OperatorDataType.Boolean, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        try
        {
            _ = Read(Text(execution, "value").Value, Settings(), cancellationToken);
            return ValueTask.FromResult(Output(new OperatorBoolean(true)));
        }
        catch (OperatorExecutionException exception) when (exception.Code == "operator.xml.invalid")
        {
            return ValueTask.FromResult(Output(new OperatorBoolean(false)));
        }
    }
}

internal sealed class XmlDtdValidateExecutor(OperatorBuiltInNodeConfiguration configuration, bool standalone) : XmlExecutor(
    standalone ? "operator.transform.validate-xml-standalone-dtd" : "operator.transform.validate-xml-dtd",
    [Input("value", OperatorDataType.Text), Input("dtd", OperatorDataType.Text, standalone)],
    OperatorDataType.Boolean, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var value = Text(execution, "value").Value;
        var dtd = (standalone ? Text(execution, "dtd") : Text(execution, "dtd", "")).Value;
        CheckTextLength(dtd, "DTD");
        if (standalone && dtd.Length == 0)
        {
            return ValueTask.FromResult(Output(new OperatorBoolean(false)));
        }
        if (dtd.Length != 0)
        {
            if (!standalone && dtd.Contains("]>", StringComparison.Ordinal))
            {
                return ValueTask.FromResult(Output(new OperatorBoolean(false)));
            }
            try
            {
                CheckTextLength(value, "XML");
                if (standalone && (long)value.Length + dtd.Length > Configuration.MaximumTextCharacters)
                {
                    throw Error("operator.resource.limit", "XML and DTD exceed the configured character limit.");
                }
                var context = new XmlParserContext(null, null, "operator", null,
                    standalone ? SuppliedDtdXmlResolver.SystemId : null, standalone ? null : dtd, "", null, XmlSpace.None);
                var scanSettings = Settings();
                if (standalone)
                {
                    scanSettings.XmlResolver = new SuppliedDtdXmlResolver(dtd, cancellationToken);
                }
                using var input = new StringReader(value);
                using var reader = XmlReader.Create(input, scanSettings, context);
                var name = "";
                while (reader.Read())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (reader.NodeType == XmlNodeType.DocumentType)
                    {
                        return ValueTask.FromResult(Output(new OperatorBoolean(false)));
                    }
                    if (reader.NodeType == XmlNodeType.Element)
                    {
                        name = reader.Name;
                        break;
                    }
                }
                if (name.Length == 0)
                {
                    return ValueTask.FromResult(Output(new OperatorBoolean(false)));
                }
                var doctype = standalone
                    ? $"<!DOCTYPE {name} SYSTEM \"{SuppliedDtdXmlResolver.SystemId}\">"
                    : $"<!DOCTYPE {name} [{dtd}]>";
                if ((long)value.Length + doctype.Length + (standalone ? dtd.Length : 0) > Configuration.MaximumTextCharacters)
                {
                    throw Error("operator.resource.limit", "XML and DTD exceed the configured character limit.");
                }
                var start = value.StartsWith('\uFEFF') ? 1 : 0;
                var declaration = value.AsSpan(start).StartsWith("<?xml ", StringComparison.Ordinal)
                    || value.AsSpan(start).StartsWith("<?xml\t", StringComparison.Ordinal)
                    || value.AsSpan(start).StartsWith("<?xml\r", StringComparison.Ordinal)
                    || value.AsSpan(start).StartsWith("<?xml\n", StringComparison.Ordinal);
                var position = declaration ? value.IndexOf("?>", start, StringComparison.Ordinal) + 2 : start;
                value = value.Insert(position, doctype);
            }
            catch (XmlException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                return ValueTask.FromResult(Output(new OperatorBoolean(false)));
            }
            catch (OperatorExecutionException exception) when (exception.Code == "operator.xml.invalid")
            {
                return ValueTask.FromResult(Output(new OperatorBoolean(false)));
            }
        }

        var valid = true;
        XmlReaderSettings ValidationSettings()
        {
            var settings = Settings();
            if (standalone)
            {
                settings.XmlResolver = new SuppliedDtdXmlResolver(dtd, cancellationToken);
            }
            settings.ValidationType = ValidationType.DTD;
            settings.ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings;
            settings.ValidationEventHandler += (_, _) => valid = false;
            return settings;
        }
        try
        {
            var document = Read(value, ValidationSettings, cancellationToken);
            return ValueTask.FromResult(Output(new OperatorBoolean(valid && (dtd.Length != 0 || document.DocumentType is not null))));
        }
        catch (OperatorExecutionException exception) when (exception.Code == "operator.xml.invalid")
        {
            return ValueTask.FromResult(Output(new OperatorBoolean(false)));
        }
    }
}

internal sealed class XmlSchemaValidateExecutor(OperatorBuiltInNodeConfiguration configuration) : XmlExecutor(
    "operator.transform.validate-xml-schema",
    [Input("value", OperatorDataType.Text), Input("schema", OperatorDataType.Text)], OperatorDataType.Boolean, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        var schemaText = Text(execution, "schema").Value;
        var xmlText = Text(execution, "value").Value;
        CheckTextLength(schemaText, "XML schema");
        CheckTextLength(xmlText, "XML");
        if (schemaText.Length > 0 && xmlText.Length > Configuration.MaximumXmlSchemaEvaluations / schemaText.Length)
        {
            throw Error("operator.resource.limit", "XML Schema evaluation exceeds the configured work limit.");
        }

        var schemaValid = true;
        var schemas = new XmlSchemaSet { XmlResolver = new RejectExternalXmlResolver() };
        schemas.ValidationEventHandler += (_, _) => schemaValid = false;
        try
        {
            XDocument schemaDocument;
            try
            {
                schemaDocument = Read(schemaText, Settings(DtdProcessing.Prohibit), cancellationToken);
            }
            catch (OperatorExecutionException exception) when (exception.Code == "operator.xml.invalid")
            {
                throw Error("operator.xml.schema.invalid", "The XML Schema is invalid.");
            }
            foreach (var facet in schemaDocument.Descendants(XName.Get("pattern", XmlSchema.Namespace)))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (facet.Attribute("value") is { } value)
                {
                    CheckPattern(value.Value, cancellationToken);
                }
            }

            using var input = new StringReader(schemaText);
            using var reader = XmlReader.Create(input, Settings(DtdProcessing.Prohibit));
            var schema = XmlSchema.Read(reader, (_, _) => schemaValid = false);
            if (schema is null || schema.Includes.Count != 0)
            {
                throw Error("operator.xml.schema.invalid", "The XML Schema is invalid or requires external resources.");
            }
            schemas.Add(schema);
            schemas.Compile();
            if (!schemaValid)
            {
                throw Error("operator.xml.schema.invalid", "The XML Schema is invalid.");
            }
        }
        catch (XmlException)
        {
            throw Error("operator.xml.schema.invalid", "The XML Schema is invalid.");
        }
        catch (XmlSchemaException)
        {
            throw Error("operator.xml.schema.invalid", "The XML Schema is invalid.");
        }

        var valid = true;
        var settings = Settings(DtdProcessing.Prohibit);
        settings.ValidationType = ValidationType.Schema;
        settings.Schemas = schemas;
        settings.ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings;
        settings.ValidationEventHandler += (_, _) => valid = false;
        try
        {
            _ = Read(xmlText, settings, cancellationToken);
            return ValueTask.FromResult(Output(new OperatorBoolean(valid)));
        }
        catch (OperatorExecutionException exception) when (exception.Code == "operator.xml.invalid")
        {
            return ValueTask.FromResult(Output(new OperatorBoolean(false)));
        }
    }

    private void CheckPattern(string pattern, CancellationToken cancellationToken)
    {
        if (pattern.Length > Configuration.MaximumRegexPatternCharacters)
        {
            throw Error("operator.resource.limit", "XML Schema patterns exceed the configured length limit.");
        }

        var inClass = false;
        var classFirst = false;
        var repeatable = false;
        for (var index = 0; index < pattern.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var character = pattern[index];
            if (character == '[' && !inClass)
            {
                inClass = true;
                classFirst = true;
                repeatable = false;
            }
            else if (character == ']' && inClass)
            {
                if (classFirst)
                {
                    throw Error("operator.xml.schema.invalid", "The XML Schema pattern is invalid.");
                }

                inClass = false;
                repeatable = true;
            }
            else if (inClass && character == '^' && classFirst)
            {
                classFirst = false;
            }
            else if (character == '\\')
            {
                if (++index == pattern.Length)
                {
                    throw Error("operator.xml.schema.invalid", "The XML Schema pattern is invalid.");
                }

                if (pattern[index] is 'p' or 'P')
                {
                    if (++index >= pattern.Length || pattern[index] != '{')
                    {
                        throw Error("operator.xml.schema.invalid", "The XML Schema pattern is invalid.");
                    }

                    var start = ++index;
                    while (index < pattern.Length && (char.IsAsciiLetterOrDigit(pattern[index]) || pattern[index] == '-'))
                    {
                        index++;
                    }
                    if (index == start || index >= pattern.Length || pattern[index] != '}')
                    {
                        throw Error("operator.xml.schema.invalid", "The XML Schema pattern is invalid.");
                    }
                }
                else if (@"dDsSwWiIcCnrt\|.-^?*+{}()[]".IndexOf(pattern[index]) < 0)
                {
                    throw Error("operator.xml.schema.unsupported", "The XML Schema pattern is unsupported.");
                }

                if (inClass)
                {
                    classFirst = false;
                }
                repeatable = true;
            }
            else if (inClass && (char.IsAsciiLetterOrDigit(character)
                || character is ' ' or '_' or '-' or '*' or '+' or '?' or '.' or '|'))
            {
                classFirst = false;
            }
            else if (!inClass && character is '*' or '+' or '?' && repeatable && index == pattern.Length - 1)
            {
                repeatable = false;
            }
            else if (!inClass && character is '.' or '|')
            {
                repeatable = character == '.';
            }
            else if (!inClass && character == '{')
            {
                if (!repeatable)
                {
                    throw Error("operator.xml.schema.invalid", "The XML Schema pattern is invalid.");
                }

                CheckCountedRepetition(pattern, ref index);
                repeatable = false;
            }
            else if (!inClass && (char.IsAsciiLetterOrDigit(character) || character is ' ' or '_' or '-'))
            {
                repeatable = true;
            }
            else
            {
                throw Error("operator.xml.schema.unsupported", "The XML Schema pattern is unsupported.");
            }
        }
        if (inClass)
        {
            throw Error("operator.xml.schema.invalid", "The XML Schema pattern is invalid.");
        }
    }

    private void CheckCountedRepetition(string pattern, ref int index)
    {
        index++;
        var minimum = ReadCount(pattern, ref index);
        var maximum = minimum;
        if (index < pattern.Length && pattern[index] == ',')
        {
            index++;
            if (index < pattern.Length && char.IsAsciiDigit(pattern[index]))
            {
                maximum = ReadCount(pattern, ref index);
                if (maximum < minimum)
                {
                    throw Error("operator.xml.schema.invalid", "The XML Schema pattern is invalid.");
                }
            }
            else
            {
                maximum = Configuration.MaximumTextCharacters;
            }
        }

        if (index >= pattern.Length || pattern[index] != '}')
        {
            throw Error("operator.xml.schema.invalid", "The XML Schema pattern is invalid.");
        }

        if (maximum < minimum)
        {
            throw Error("operator.xml.schema.invalid", "The XML Schema pattern is invalid.");
        }
    }

    private int ReadCount(string pattern, ref int index)
    {
        if (index >= pattern.Length || !char.IsAsciiDigit(pattern[index]))
        {
            throw Error("operator.xml.schema.invalid", "The XML Schema pattern is invalid.");
        }

        var count = 0;
        var limit = Configuration.MaximumTextCharacters;
        while (index < pattern.Length && char.IsAsciiDigit(pattern[index]))
        {
            var digit = pattern[index++] - '0';
            if (count > limit / 10 || count == limit / 10 && digit > limit % 10)
            {
                throw Error("operator.resource.limit", "XML Schema repetition exceeds the configured text limit.");
            }

            count = count * 10 + digit;
        }

        return count;
    }
}

internal sealed class XmlParseExecutor(OperatorBuiltInNodeConfiguration configuration) : XmlExecutor(
    "operator.transform.parse-xml", [Input("value", OperatorDataType.Text)], OperatorDataType.Object, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        var document = Read(Text(execution, "value").Value, Settings(), cancellationToken);
        var root = document.Root ?? throw Error("operator.xml.invalid", "The XML document has no root element.");
        return ValueTask.FromResult(Output(Convert(root, cancellationToken)));
    }

    private static OperatorObject Convert(XElement element, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var attributes = element.Attributes().Select(attribute => (OperatorValue)new OperatorObject(
            ImmutableDictionary<string, OperatorValue>.Empty
                .Add("name", new OperatorText(attribute.Name.ToString()))
                .Add("value", new OperatorText(attribute.Value)))).ToImmutableArray();
        var children = element.Nodes().Select(node => node switch
        {
            XElement child => (OperatorValue)Convert(child, cancellationToken),
            XText text => new OperatorText(text.Value),
            XComment comment => new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("comment", new OperatorText(comment.Value))),
            XProcessingInstruction instruction => new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("target", new OperatorText(instruction.Target))
                .Add("data", new OperatorText(instruction.Data))),
            _ => throw Error("operator.xml.unsupported", "The XML node cannot be represented.")
        }).ToImmutableArray();
        return new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
            .Add("name", new OperatorText(element.Name.ToString()))
            .Add("attributes", new OperatorList(attributes))
            .Add("children", new OperatorList(children)));
    }
}

internal sealed class XmlFormatExecutor(bool indented, OperatorBuiltInNodeConfiguration configuration) : XmlExecutor(
    indented ? "operator.transform.beautify-xml" : "operator.transform.minify-xml",
    [Input("value", OperatorDataType.Text)], OperatorDataType.Text, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        var document = Read(Text(execution, "value").Value, Settings(), cancellationToken);
        if (!indented && document.Root is { } root)
        {
            RemoveFormattingWhitespace(root, false, cancellationToken);
        }
        var output = new StringBuilder();
        using var text = new OperatorTextOutputWriter(output, Configuration.MaximumTextCharacters, cancellationToken);
        using (var writer = XmlWriter.Create(text, new XmlWriterSettings
        {
            Indent = indented,
            OmitXmlDeclaration = document.Declaration is null,
            NewLineHandling = NewLineHandling.None
        }))
        {
            document.Save(writer);
        }
        return ValueTask.FromResult(Output(new OperatorText(output.ToString())));
    }

    private static void RemoveFormattingWhitespace(XElement element, bool preserve, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        preserve = (string?)element.Attribute(XNamespace.Xml + "space") switch
        {
            "preserve" => true,
            "default" => false,
            _ => preserve
        };
        if (!preserve && element.Elements().Any()
            && !element.Nodes().OfType<XText>().Any(text => text is XCData || !string.IsNullOrWhiteSpace(text.Value)))
        {
            element.Nodes().OfType<XText>().Where(text => text is not XCData && string.IsNullOrWhiteSpace(text.Value)).Remove();
        }
        foreach (var child in element.Elements())
        {
            RemoveFormattingWhitespace(child, preserve, cancellationToken);
        }
    }
}
