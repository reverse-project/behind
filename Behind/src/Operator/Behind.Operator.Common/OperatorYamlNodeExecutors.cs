using System.Collections.Immutable;
using System.Globalization;
using System.Numerics;
using System.Text;
using Behind.Common;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlParser = YamlDotNet.Core.Parser;

namespace Behind.Operator.Common;

public static class OperatorYamlNodeExecutors
{
    public static ImmutableArray<IOperatorNodeExecutor> CreateAll(OperatorBuiltInNodeConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.Validate();
        ImmutableArray<IOperatorNodeExecutor> executors =
        [
            new YamlValidateExecutor(configuration),
            new YamlParseExecutor(configuration),
            new YamlFormatExecutor(false, configuration),
            new YamlFormatExecutor(true, configuration)
        ];
        return executors.AddRange(executors.Select(executor => new ExecutionStageNodeExecutor(executor)));
    }
}

internal abstract class YamlExecutor(
    string key,
    ImmutableArray<OperatorPort> inputs,
    OperatorDataType output,
    OperatorBuiltInNodeConfiguration configuration,
    ImmutableArray<OperatorPort> outputs = default)
    : BuiltInExecutor(key, key, OperatorNodeKind.Transformer, OperatorStage.DataCollection,
        inputs, output, configuration, OperatorRetrySafety.Idempotent, outputPorts: outputs)
{
    protected YamlDocumentSet ReadYaml(
        string text,
        CancellationToken cancellationToken,
        Action<ParsingEvent>? onEvent = null)
    {
        CheckTextLength(text, "YAML");
        try
        {
            _ = new UTF8Encoding(false, true).GetByteCount(text);
        }
        catch (EncoderFallbackException)
        {
            throw Error("operator.yaml.invalid", "The YAML text contains invalid Unicode.");
        }

        try
        {
            using var reader = new StringReader(text);
            var parser = new YamlParser(reader);
            var documentSet = new YamlDocumentSet(Configuration);
            while (parser.MoveNext())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var yamlEvent = parser.Current
                    ?? throw Error("operator.yaml.invalid", "The YAML parser returned an empty event.");
                documentSet.Accept(yamlEvent, cancellationToken);
                onEvent?.Invoke(yamlEvent);
            }

            cancellationToken.ThrowIfCancellationRequested();
            return documentSet;
        }
        catch (YamlException)
        {
            throw Error("operator.yaml.invalid", "The YAML document is invalid.");
        }
    }
}

internal sealed class YamlValidateExecutor(OperatorBuiltInNodeConfiguration configuration) : YamlExecutor(
    "operator.transform.validate-yaml", [Input("value", OperatorDataType.Text)], OperatorDataType.Boolean, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var documents = ReadYaml(Text(execution, "value").Value, cancellationToken);
            return ValueTask.FromResult(Output(new OperatorBoolean(
                !documents.HasDuplicateScalarKeys(cancellationToken))));
        }
        catch (OperatorExecutionException exception) when (exception.Code == "operator.yaml.invalid")
        {
            return ValueTask.FromResult(Output(new OperatorBoolean(false)));
        }
    }
}

internal sealed class YamlFormatExecutor(
    bool indented,
    OperatorBuiltInNodeConfiguration configuration)
    : YamlExecutor(
        indented ? "operator.transform.beautify-yaml" : "operator.transform.minify-yaml",
        [Input("value", OperatorDataType.Text)],
        OperatorDataType.Text,
        configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var output = new StringBuilder();
        using var writer = new OperatorTextOutputWriter(output, Configuration.MaximumTextCharacters, cancellationToken);
        var emitter = new Emitter(writer);
        try
        {
            _ = ReadYaml(Text(execution, "value").Value, cancellationToken, yamlEvent =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                emitter.Emit(yamlEvent switch
                {
                    SequenceStart sequence => new SequenceStart(sequence.Anchor, sequence.Tag, sequence.IsImplicit,
                        indented ? SequenceStyle.Block : SequenceStyle.Flow),
                    MappingStart mapping => new MappingStart(mapping.Anchor, mapping.Tag, mapping.IsImplicit,
                        indented ? MappingStyle.Block : MappingStyle.Flow),
                    Scalar scalar when !indented => new Scalar(scalar.Anchor, scalar.Tag, scalar.Value, ScalarStyle.Any,
                        scalar.IsPlainImplicit, scalar.IsQuotedImplicit, Mark.Empty, Mark.Empty, scalar.IsKey),
                    _ => yamlEvent
                });
            });
        }
        catch (YamlException)
        {
            throw Error("operator.yaml.invalid", "The YAML document is invalid.");
        }

        var result = output.ToString();
        CheckTextLength(result, "formatted YAML");
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Output(new OperatorText(result)));
    }
}

internal sealed class OperatorTextOutputWriter(StringBuilder output, int limit, CancellationToken cancellationToken) : TextWriter
{
    public override Encoding Encoding => Encoding.UTF8;

    public override void Write(char value)
    {
        CheckLength(1);
        output.Append(value);
    }

    public override void Write(string? value)
    {
        if (value is not null)
        {
            CheckLength(value.Length);
            output.Append(value);
        }
    }

    public override void Write(char[] buffer, int index, int count)
    {
        CheckLength(count);
        output.Append(buffer, index, count);
    }

    public override void Write(ReadOnlySpan<char> buffer)
    {
        CheckLength(buffer.Length);
        output.Append(buffer);
    }

    private void CheckLength(int count)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (output.Length + (long)count > limit)
        {
            throw new OperatorExecutionException("operator.resource.limit", "Formatted text exceeds the configured character limit.");
        }
    }
}

internal sealed class YamlParseExecutor(OperatorBuiltInNodeConfiguration configuration) : YamlExecutor(
    "operator.transform.parse-yaml",
    [Input("value", OperatorDataType.Text)],
    OperatorDataType.Object,
    configuration,
    [
        new OperatorPort("object", OperatorDataType.Object, false),
        new OperatorPort("list", OperatorDataType.List, false),
        new OperatorPort("text", OperatorDataType.Text, false),
        new OperatorPort("number", OperatorDataType.Number, false),
        new OperatorPort("boolean", OperatorDataType.Boolean, false)
    ])
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var documents = ReadYaml(Text(execution, "value").Value, cancellationToken, _ => { });
        if (documents.Documents.Count != 1)
        {
            throw Error("operator.yaml.document", "Parsing requires exactly one YAML document.");
        }

        var value = ConvertValue(documents.Documents[0], cancellationToken);
        var port = value switch
        {
            OperatorObject => "object",
            OperatorList => "list",
            OperatorText => "text",
            OperatorNumber => "number",
            OperatorBoolean => "boolean",
            _ => throw Error("operator.yaml.unsupported", "The YAML value cannot be represented.")
        };
        return ValueTask.FromResult(Output(port, value));
    }

    private OperatorValue ConvertValue(YamlValueNode root, CancellationToken cancellationToken)
    {
        var stack = new Stack<YamlConversionFrame>();
        var active = new HashSet<YamlValueNode>(ReferenceEqualityComparer.Instance);
        var converted = new Dictionary<YamlValueNode, YamlConvertedValue>(ReferenceEqualityComparer.Instance);
        Option<YamlConvertedValue> result = default;
        stack.Push(new YamlConversionFrame(root, 1));

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var frame = stack.Peek();
            if (!frame.Initialized)
            {
                if (frame.Node.Kind != YamlNodeKind.Scalar
                    && frame.Depth > Configuration.MaximumStructuredDataDepth)
                {
                    throw Error("operator.resource.limit", "YAML nesting exceeds the configured depth limit.");
                }

                if (frame.Node.Kind != YamlNodeKind.Scalar
                    && !frame.Node.Tag.IsEmpty
                    && !frame.Node.Tag.IsNonSpecific
                    && frame.Node.Tag != (frame.Node.Kind == YamlNodeKind.Sequence
                        ? "tag:yaml.org,2002:seq"
                        : "tag:yaml.org,2002:map"))
                {
                    throw Error("operator.yaml.tag", "The YAML collection has an unsupported explicit tag.");
                }

                if (active.Contains(frame.Node))
                {
                    throw Error("operator.yaml.cycle", "Cyclic YAML aliases cannot be represented as Operator values.");
                }

                if (converted.TryGetValue(frame.Node, out var reused))
                {
                    if (frame.Node.Kind != YamlNodeKind.Scalar
                        && frame.Depth + reused.Depth - 1 > Configuration.MaximumStructuredDataDepth)
                    {
                        throw Error("operator.resource.limit", "YAML aliases exceed the configured depth limit.");
                    }

                    stack.Pop();
                    Deliver(reused);
                    continue;
                }

                active.Add(frame.Node);
                frame.Initialized = true;
                if (frame.Node.Kind == YamlNodeKind.Scalar)
                {
                    Complete(new YamlConvertedValue(ConvertScalar(frame.Node), 0, 1));
                    continue;
                }
            }

            var childCount = ChildCount(frame.Node);
            if (frame.NextChild < childCount)
            {
                var childIndex = frame.NextChild++;
                var child = ChildAt(frame.Node, childIndex);
                stack.Push(new YamlConversionFrame(child, frame.Depth + 1));
                continue;
            }

            OperatorValue collection = frame.Node.Kind switch
            {
                YamlNodeKind.Sequence => new OperatorList(frame.Results.ToImmutableArray()),
                YamlNodeKind.Mapping => ConvertMapping(frame.Node, frame.Results),
                _ => throw Error("operator.yaml.unsupported", "The YAML value cannot be represented.")
            };
            Complete(new YamlConvertedValue(collection, frame.MaximumChildDepth + 1, frame.ItemCount));
        }

        return result.Match(
            () => throw Error("operator.yaml.invalid", "The YAML document has no root value."),
            value => value.Value);

        void Complete(YamlConvertedValue value)
        {
            var frame = stack.Pop();
            active.Remove(frame.Node);
            converted.Add(frame.Node, value);
            Deliver(value);
        }

        void Deliver(YamlConvertedValue value)
        {
            if (stack.Count == 0)
            {
                result = value;
            }
            else
            {
                var parent = stack.Peek();
                parent.Results.Add(value.Value);
                if (parent.Node.Kind != YamlNodeKind.Mapping || parent.NextChild % 2 == 0)
                {
                    parent.ItemCount += value.Items;
                }

                if (parent.ItemCount > Configuration.MaximumListItems)
                {
                    throw Error("operator.resource.limit", "YAML values exceed the configured item limit.");
                }

                parent.MaximumChildDepth = Math.Max(parent.MaximumChildDepth, value.Depth);
            }
        }
    }

    private OperatorValue ConvertMapping(YamlValueNode node, List<OperatorValue> values)
    {
        var properties = ImmutableDictionary.CreateBuilder<string, OperatorValue>(StringComparer.Ordinal);
        for (var index = 0; index < node.Mapping.Count; index++)
        {
            var key = values[index * 2] switch
            {
                OperatorText text => text.Value,
                _ => throw Error("operator.yaml.key", "YAML mapping keys must be text scalars.")
            };
            var keyNode = node.Mapping[index].Key;
            if (key == "<<"
                && (keyNode.Tag == "tag:yaml.org,2002:merge"
                    || keyNode.ScalarStyle == ScalarStyle.Plain
                    && (keyNode.Tag.IsEmpty || keyNode.Tag == "?")))
            {
                throw Error("operator.yaml.merge", "YAML merge keys are not supported.");
            }

            if (!properties.TryAdd(key, values[index * 2 + 1]))
            {
                throw Error("operator.yaml.duplicate", "YAML mapping keys must be unique.");
            }
        }

        return new OperatorObject(properties.ToImmutable());
    }

    private OperatorValue ConvertScalar(YamlValueNode node)
    {
        var value = node.ScalarValue;
        var tag = node.Tag;
        var implicitTag = tag.IsEmpty || tag == "?";
        if (tag == "!" || tag == "tag:yaml.org,2002:str"
            || implicitTag && node.ScalarStyle != ScalarStyle.Plain)
        {
            return new OperatorText(value);
        }

        if (!implicitTag && tag != "tag:yaml.org,2002:bool" && tag != "tag:yaml.org,2002:null"
            && tag != "tag:yaml.org,2002:int" && tag != "tag:yaml.org,2002:float")
        {
            throw Error("operator.yaml.tag", "The YAML scalar has an unsupported explicit tag.");
        }

        if (implicitTag && node.ScalarStyle == ScalarStyle.Plain
            && (value.Length == 0 || value is "~" or "null" or "Null" or "NULL"))
        {
            throw Error("operator.yaml.unsupported", "YAML null cannot be represented as an Operator value.");
        }

        if (implicitTag && node.ScalarStyle == ScalarStyle.Plain
            || tag == "tag:yaml.org,2002:bool")
        {
            if (TryBoolean(value, out var boolean))
            {
                return new OperatorBoolean(boolean);
            }

            if (tag == "tag:yaml.org,2002:bool")
            {
                throw Error("operator.yaml.boolean", "The YAML boolean scalar is invalid.");
            }
        }

        if (tag == "tag:yaml.org,2002:null")
        {
            throw Error("operator.yaml.unsupported", "YAML null cannot be represented as an Operator value.");
        }

        if (IsNonFiniteNumber(value))
        {
            throw Error("operator.yaml.number", "Non-finite YAML numbers cannot be represented exactly.");
        }

        if (tag == "tag:yaml.org,2002:int")
        {
            if (!TryParseInteger(value, out var taggedInteger))
            {
                throw Error("operator.yaml.number", "The YAML integer cannot be represented exactly.");
            }

            return new OperatorNumber(taggedInteger);
        }

        if (tag == "tag:yaml.org,2002:float")
        {
            if (!TryParseNumber(value, out var floating))
            {
                throw Error("operator.yaml.number", "The YAML number cannot be represented exactly.");
            }

            return new OperatorNumber(floating);
        }

        if (TryParseInteger(value, out var integer))
        {
            return new OperatorNumber(integer);
        }

        if (TryParseNumber(value, out var number))
        {
            return new OperatorNumber(number);
        }

        if (IsIntegerSyntax(value) || IsDecimalSyntax(value))
        {
            throw Error("operator.yaml.number", "The YAML number cannot be represented exactly.");
        }

        return new OperatorText(value);
    }

    private static bool TryBoolean(string value, out bool result)
    {
        if (string.Equals(value, "true", StringComparison.OrdinalIgnoreCase))
        {
            result = true;
            return true;
        }

        if (string.Equals(value, "false", StringComparison.OrdinalIgnoreCase))
        {
            result = false;
            return true;
        }

        result = false;
        return false;
    }

    private static bool IsNonFiniteNumber(string value)
    {
        var unsigned = value.StartsWith('+') || value.StartsWith('-') ? value[1..] : value;
        return string.Equals(unsigned, ".inf", StringComparison.OrdinalIgnoreCase)
            || string.Equals(unsigned, ".nan", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsIntegerSyntax(string value)
    {
        if (!TryNormalizeSeparators(value, out var normalized))
        {
            return false;
        }

        var index = normalized.StartsWith('+') || normalized.StartsWith('-') ? 1 : 0;
        if (index >= normalized.Length)
        {
            return false;
        }

        if (normalized.Length > index + 2 && normalized[index] == '0'
            && normalized[index + 1] is 'x' or 'X' or 'o' or 'O' or 'b' or 'B')
        {
            var radix = normalized[index + 1] is 'x' or 'X' ? 16
                : normalized[index + 1] is 'o' or 'O' ? 8
                : 2;
            index += 2;
            if (index == normalized.Length)
            {
                return false;
            }

            for (; index < normalized.Length; index++)
            {
                var digit = HexDigit(normalized[index]);
                if (digit < 0 || digit >= radix)
                {
                    return false;
                }
            }

            return true;
        }

        for (; index < normalized.Length; index++)
        {
            if (!char.IsAsciiDigit(normalized[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsDecimalSyntax(string value) =>
        TryNormalizeSeparators(value, out var normalized) && IsDecimalNumber(normalized);

    private static bool TryParseInteger(string value, out decimal result)
    {
        if (!TryNormalizeSeparators(value, out var normalized))
        {
            result = default;
            return false;
        }

        var signLength = normalized.StartsWith('+') || normalized.StartsWith('-') ? 1 : 0;
        if (normalized.Length > signLength + 2 && normalized[signLength] == '0'
            && normalized[signLength + 1] is 'x' or 'X' or 'o' or 'O' or 'b' or 'B')
        {
            var radix = normalized[signLength + 1] is 'x' or 'X' ? 16
                : normalized[signLength + 1] is 'o' or 'O' ? 8
                : 2;
            var magnitude = BigInteger.Zero;
            var maximum = (BigInteger)decimal.MaxValue;
            for (var index = signLength + 2; index < normalized.Length; index++)
            {
                var digit = HexDigit(normalized[index]);
                if (digit < 0 || digit >= radix)
                {
                    result = default;
                    return false;
                }

                magnitude = magnitude * radix + digit;
                if (magnitude > maximum)
                {
                    result = default;
                    return false;
                }
            }

            if (signLength == 1 && normalized[0] == '-')
            {
                magnitude = -magnitude;
            }

            try
            {
                result = (decimal)magnitude;
                return true;
            }
            catch (OverflowException)
            {
                result = default;
                return false;
            }
        }

        return decimal.TryParse(normalized, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out result)
            && !normalized.Contains('.', StringComparison.Ordinal)
            && !normalized.Contains('e', StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryParseNumber(string value, out decimal result)
    {
        if (!TryNormalizeSeparators(value, out var normalized) || !IsDecimalNumber(normalized)
            || !decimal.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out result))
        {
            result = default;
            return false;
        }

        return OperatorNumericText.RepresentsExactly(normalized, result);
    }

    private static bool TryNormalizeSeparators(string value, out string normalized)
    {
        var output = new StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            var character = value[index];
            if (character == '_')
            {
                if (index == 0 || index == value.Length - 1
                    || !char.IsAsciiLetterOrDigit(value[index - 1])
                    || !char.IsAsciiLetterOrDigit(value[index + 1]))
                {
                    normalized = "";
                    return false;
                }

                continue;
            }

            output.Append(character);
        }

        normalized = output.ToString();
        return true;
    }

    private static bool IsDecimalNumber(string value)
    {
        var index = value.StartsWith('+') || value.StartsWith('-') ? 1 : 0;
        var digits = 0;
        while (index < value.Length && char.IsAsciiDigit(value[index]))
        {
            digits++;
            index++;
        }

        if (index < value.Length && value[index] == '.')
        {
            index++;
            while (index < value.Length && char.IsAsciiDigit(value[index]))
            {
                digits++;
                index++;
            }
        }

        if (digits == 0)
        {
            return false;
        }

        if (index < value.Length && value[index] is 'e' or 'E')
        {
            index++;
            if (index < value.Length && value[index] is '+' or '-')
            {
                index++;
            }

            var exponentDigits = 0;
            while (index < value.Length && char.IsAsciiDigit(value[index]))
            {
                exponentDigits++;
                index++;
            }

            if (exponentDigits == 0)
            {
                return false;
            }
        }

        return index == value.Length;
    }

    private static int HexDigit(char character) => character switch
    {
        >= '0' and <= '9' => character - '0',
        >= 'a' and <= 'f' => character - 'a' + 10,
        >= 'A' and <= 'F' => character - 'A' + 10,
        _ => -1
    };

    private static int ChildCount(YamlValueNode node) => node.Kind switch
    {
        YamlNodeKind.Sequence => node.Sequence.Count,
        YamlNodeKind.Mapping => checked(node.Mapping.Count * 2),
        _ => 0
    };

    private static YamlValueNode ChildAt(YamlValueNode node, int index) => node.Kind switch
    {
        YamlNodeKind.Sequence => node.Sequence[index],
        YamlNodeKind.Mapping => index % 2 == 0 ? node.Mapping[index / 2].Key : node.Mapping[index / 2].Value,
        _ => throw new InvalidOperationException()
    };
}

internal sealed class YamlDocumentSet(OperatorBuiltInNodeConfiguration configuration)
{
    private readonly Stack<YamlBuildFrame> _stack = new();
    private readonly Dictionary<AnchorName, YamlValueNode> _anchors = [];
    private Option<YamlValueNode> _root;
    private int _documentCount;
    private int _depth;
    private int _nodeCount;

    public List<YamlValueNode> Documents { get; } = [];

    public bool HasDuplicateScalarKeys(CancellationToken cancellationToken)
    {
        var pending = new Stack<YamlValueNode>(Documents);
        var visited = new HashSet<YamlValueNode>(ReferenceEqualityComparer.Instance);
        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var node = pending.Pop();
            if (!visited.Add(node))
            {
                continue;
            }

            if (node.Kind == YamlNodeKind.Sequence)
            {
                foreach (var child in node.Sequence)
                {
                    pending.Push(child);
                }
            }
            else if (node.Kind == YamlNodeKind.Mapping)
            {
                var keys = new HashSet<(TagName Tag, string Value)>();
                foreach (var pair in node.Mapping)
                {
                    if (pair.Key.Kind == YamlNodeKind.Scalar
                        && !keys.Add((pair.Key.Tag, pair.Key.ScalarValue)))
                    {
                        return true;
                    }

                    pending.Push(pair.Key);
                    pending.Push(pair.Value);
                }
            }
        }

        return false;
    }

    public void Accept(ParsingEvent yamlEvent, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        switch (yamlEvent)
        {
            case DocumentStart:
                _anchors.Clear();
                _root = default;
                _documentCount++;
                if (_documentCount > configuration.MaximumListItems)
                {
                    throw new OperatorExecutionException("operator.resource.limit", "YAML documents exceed the configured item limit.");
                }

                break;
            case DocumentEnd:
                if (_stack.Count > 0)
                {
                    throw new OperatorExecutionException("operator.yaml.invalid", "The YAML document is incomplete.");
                }

                Documents.Add(_root.GetOrElse(() => YamlValueNode.Null()));
                _root = default;
                break;
            case SequenceStart sequence:
                IncreaseDepth();
                var sequenceNode = Anchored(YamlValueNode.SequenceNode(), sequence.Anchor, sequence.Tag);
                AddNode(sequenceNode);
                _stack.Push(new YamlBuildFrame(sequenceNode));
                break;
            case MappingStart mapping:
                IncreaseDepth();
                var mappingNode = Anchored(YamlValueNode.MappingNode(), mapping.Anchor, mapping.Tag);
                AddNode(mappingNode);
                _stack.Push(new YamlBuildFrame(mappingNode));
                break;
            case SequenceEnd:
                _depth--;
                if (_stack.Count == 0)
                {
                    throw new OperatorExecutionException("operator.yaml.invalid", "The YAML collection is unbalanced.");
                }

                _stack.Pop();
                break;
            case MappingEnd:
                _depth--;
                if (_stack.Count == 0)
                {
                    throw new OperatorExecutionException("operator.yaml.invalid", "The YAML collection is unbalanced.");
                }

                if (!_stack.Peek().PendingKey.IsNone())
                {
                    AddNode(YamlValueNode.Null());
                }

                _stack.Pop();
                break;
            case Scalar scalar:
                AddNode(Anchored(YamlValueNode.ScalarNode(scalar.Value, scalar.Style), scalar.Anchor, scalar.Tag));
                break;
            case AnchorAlias alias:
                if (!_anchors.TryGetValue(alias.Value, out var target))
                {
                    throw new OperatorExecutionException("operator.yaml.alias", "The YAML alias has no matching anchor.");
                }

                AddNode(target);
                break;
        }
    }

    private void IncreaseDepth()
    {
        if (_depth >= configuration.MaximumStructuredDataDepth)
        {
            throw new OperatorExecutionException("operator.resource.limit", "YAML nesting exceeds the configured depth limit.");
        }

        _depth++;
    }

    private YamlValueNode Anchored(YamlValueNode node, AnchorName anchor, TagName tag)
    {
        node.Anchor = anchor;
        node.Tag = tag;
        if (!anchor.IsEmpty)
        {
            _anchors[anchor] = node;
        }

        return node;
    }

    private void AddNode(YamlValueNode node)
    {
        if (_stack.Count == 0)
        {
            CountNode();
            if (!_root.IsNone())
            {
                throw new OperatorExecutionException("operator.yaml.invalid", "A YAML document must have one root value.");
            }

            _root = node;
            return;
        }

        var parent = _stack.Peek();
        if (parent.Node.Kind == YamlNodeKind.Sequence)
        {
            CountNode();
            parent.Node.Sequence.Add(node);
        }
        else if (parent.PendingKey.IsNone())
        {
            parent.PendingKey = node;
        }
        else
        {
            CountNode();
            parent.Node.Mapping.Add(new YamlNodePair(parent.PendingKey.Match(
                () => throw new InvalidOperationException(), key => key), node));
            parent.PendingKey = default;
        }
    }

    private void CountNode()
    {
        if (_nodeCount >= configuration.MaximumListItems)
        {
            throw new OperatorExecutionException("operator.resource.limit", "YAML values exceed the configured item limit.");
        }

        _nodeCount++;
    }
}

internal sealed class YamlBuildFrame(YamlValueNode node)
{
    public YamlValueNode Node { get; } = node;
    public Option<YamlValueNode> PendingKey { get; set; }
}

internal sealed class YamlConversionFrame(YamlValueNode node, int depth)
{
    public YamlValueNode Node { get; } = node;
    public int Depth { get; } = depth;
    public List<OperatorValue> Results { get; } = [];
    public long ItemCount { get; set; } = 1;
    public int MaximumChildDepth { get; set; }
    public int NextChild { get; set; }
    public bool Initialized { get; set; }
}

internal sealed record YamlConvertedValue(OperatorValue Value, int Depth, long Items);

internal enum YamlNodeKind
{
    Scalar,
    Sequence,
    Mapping
}

internal sealed class YamlValueNode
{
    private YamlValueNode(YamlNodeKind kind)
    {
        Kind = kind;
    }

    public YamlNodeKind Kind { get; }
    public string ScalarValue { get; private init; } = "";
    public ScalarStyle ScalarStyle { get; private init; }
    public TagName Tag { get; set; }
    public AnchorName Anchor { get; set; }
    public List<YamlValueNode> Sequence { get; } = [];
    public List<YamlNodePair> Mapping { get; } = [];

    public static YamlValueNode Null() =>
        new(YamlNodeKind.Scalar) { ScalarValue = "", ScalarStyle = ScalarStyle.Plain };

    public static YamlValueNode ScalarNode(string value, ScalarStyle style) =>
        new(YamlNodeKind.Scalar) { ScalarValue = value, ScalarStyle = style };

    public static YamlValueNode SequenceNode() => new(YamlNodeKind.Sequence);

    public static YamlValueNode MappingNode() => new(YamlNodeKind.Mapping);
}

internal sealed record YamlNodePair(YamlValueNode Key, YamlValueNode Value);
