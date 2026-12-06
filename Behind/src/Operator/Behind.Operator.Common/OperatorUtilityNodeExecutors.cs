using System.Collections.Immutable;
using Behind.Common;

namespace Behind.Operator.Common;

internal sealed class OperatorDocumentUtilityExecutor(
    bool xml, OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    xml ? "operator.transform.xml" : "operator.transform.json",
    xml ? "operator.transform.xml" : "operator.transform.json",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    xml ?
    [
        Input("value", OperatorDataType.Text),
        Input("function", OperatorDataType.Text),
        Input("schema", OperatorDataType.Text, false),
        Input("dtd", OperatorDataType.Text, false)
    ] :
    [
        Input("value", OperatorDataType.Text),
        Input("function", OperatorDataType.Text),
        Input("schema", OperatorDataType.Text, false)
    ],
    OperatorDataType.Text, configuration, OperatorRetrySafety.Idempotent, outputPorts: xml ?
    [
        new OperatorPort("result", OperatorDataType.Text, false),
        new OperatorPort("valid", OperatorDataType.Boolean, false),
        new OperatorPort("object", OperatorDataType.Object, false)
    ] :
    [
        new OperatorPort("result", OperatorDataType.Text, false),
        new OperatorPort("valid", OperatorDataType.Boolean, false),
        new OperatorPort("object", OperatorDataType.Object, false),
        new OperatorPort("list", OperatorDataType.List, false),
        new OperatorPort("text", OperatorDataType.Text, false),
        new OperatorPort("number", OperatorDataType.Number, false),
        new OperatorPort("boolean", OperatorDataType.Boolean, false)
    ])
{
    public override async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        var function = Text(execution, "function").Value;
        IOperatorNodeExecutor executor = (xml, function) switch
        {
            (false, "validate") => new JsonValidateExecutor(Configuration),
            (false, "validate-schema") => new JsonSchemaValidateExecutor(Configuration),
            (false, "parse") => new JsonParseExecutor(Configuration),
            (false, "minify") => new JsonFormatExecutor(false, Configuration),
            (false, "beautify") => new JsonFormatExecutor(true, Configuration),
            (true, "validate") => new XmlValidateExecutor(Configuration),
            (true, "validate-schema") => new XmlSchemaValidateExecutor(Configuration),
            (true, "validate-dtd") => new XmlDtdValidateExecutor(Configuration, false),
            (true, "validate-standalone-dtd") => new XmlDtdValidateExecutor(Configuration, true),
            (true, "parse") => new XmlParseExecutor(Configuration),
            (true, "minify") => new XmlFormatExecutor(false, Configuration),
            (true, "beautify") => new XmlFormatExecutor(true, Configuration),
            _ => throw Error("operator.input.invalid", "The requested document utility function is unsupported.")
        };
        var result = await executor.ExecuteAsync(execution, cancellationToken);
        return result.Map(values =>
        {
            if (function.StartsWith("validate", StringComparison.Ordinal))
            {
                return values.Remove("result").Add("valid", values["result"]);
            }
            if (xml && function == "parse")
            {
                return values.Remove("result").Add("object", values["result"]);
            }
            return values;
        });
    }
}

internal sealed class OperatorCompressionUtilityExecutor(
    bool decompress, OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    decompress ? "operator.transform.decompression" : "operator.transform.compression",
    decompress ? "operator.transform.decompression" : "operator.transform.compression",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [
        Input("format", OperatorDataType.Text),
        Input("value", OperatorDataType.Text, false),
        Input("entries", OperatorDataType.List, false)
    ],
    OperatorDataType.Text, configuration, OperatorRetrySafety.Idempotent, outputPorts:
    [
        new OperatorPort("result", OperatorDataType.Text, false),
        new OperatorPort("entries", OperatorDataType.List, false)
    ])
{
    public override async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        var format = Text(execution, "format").Value;
        if (format is not ("zip" or "tar" or "gzip" or "tar-gz" or "xz" or "tar-xz"))
        {
            throw Error("operator.input.invalid", "The requested compression format is unsupported.");
        }

        var usesEntries = !decompress && format is not ("gzip" or "xz");
        var inputName = usesEntries ? "entries" : "value";
        var otherName = usesEntries ? "value" : "entries";
        if (!execution.Inputs.ContainsKey(inputName) || execution.Inputs.ContainsKey(otherName))
        {
            throw Error("operator.input.invalid", $"Supply only the '{inputName}' input for this format.");
        }

        var adapted = execution with { Inputs = execution.Inputs.SetItem("value", execution.Inputs[inputName]) };
        var result = await new ArchiveExecutor(format, decompress, Configuration).ExecuteAsync(adapted, cancellationToken);
        return result.Map(values => decompress && format is not ("gzip" or "xz")
            ? values.Remove("result").Add("entries", values["result"])
            : values);
    }
}
