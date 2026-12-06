using System.Collections.Immutable;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Behind.Common;

namespace Behind.Operator.Common;

internal sealed class HtmlParseExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.parse-html", "operator.transform.parse-html",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [Input("value", OperatorDataType.Text)], OperatorDataType.Object,
    configuration, OperatorRetrySafety.Idempotent)
{
    public override async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var text = Text(execution, "value").Value;
        CheckTextLength(text, "HTML");
        var tokens = 0;
        var parser = new HtmlParser(new HtmlParserOptions
        {
            OnToken = (_, _) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (++tokens > Configuration.MaximumListItems)
                {
                    throw Error("operator.resource.limit", "HTML exceeds the configured token limit.");
                }
            }
        });
        using var document = await parser.ParseDocumentAsync(text, cancellationToken);
        var root = document.DocumentElement ?? throw Error("operator.html.invalid", "The HTML document has no root element.");
        var pending = new Stack<(INode Node, int Depth, bool Visited)>();
        var converted = new Dictionary<INode, OperatorValue>();
        pending.Push((root, 1, false));
        var count = 1;
        while (pending.TryPop(out var entry))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (entry.Visited)
            {
                var element = (IElement)entry.Node;
                var attributes = element.Attributes.Select(attribute => (OperatorValue)new OperatorObject(
                    ImmutableDictionary<string, OperatorValue>.Empty
                        .Add("name", new OperatorText(attribute.Name))
                        .Add("value", new OperatorText(attribute.Value)))).ToImmutableArray();
                var children = Children(element).Select(child => converted[child]).ToImmutableArray();
                var fields = ImmutableDictionary<string, OperatorValue>.Empty
                    .Add("name", new OperatorText(element.LocalName))
                    .Add("attributes", new OperatorList(attributes))
                    .Add("children", new OperatorList(children));
                if (element.NamespaceUri is { } namespaceUri)
                {
                    fields = fields.Add("namespace", new OperatorText(namespaceUri));
                }
                converted.Add(element, new OperatorObject(fields));
                continue;
            }

            switch (entry.Node)
            {
                case IElement element:
                    if (entry.Depth > Configuration.MaximumStructuredDataDepth
                        || element.Attributes.Length > Configuration.MaximumListItems - count)
                    {
                        throw Error("operator.resource.limit", "HTML exceeds the configured depth or item limit.");
                    }
                    count += element.Attributes.Length;
                    var children = Children(element);
                    if (children.Length > Configuration.MaximumListItems - count)
                    {
                        throw Error("operator.resource.limit", "HTML exceeds the configured item limit.");
                    }
                    count += children.Length;
                    pending.Push((element, entry.Depth, true));
                    for (var index = children.Length - 1; index >= 0; index--)
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        pending.Push((children[index], entry.Depth + 1, false));
                    }
                    break;
                case IText node:
                    converted.Add(node, new OperatorText(node.Data));
                    break;
                case IComment node:
                    converted.Add(node, new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                        .Add("comment", new OperatorText(node.Data))));
                    break;
                default:
                    throw Error("operator.html.unsupported", "The HTML node cannot be represented.");
            }
        }
        return Output(converted[root]);
    }

    private static INodeList Children(IElement element) =>
        element is IHtmlTemplateElement template ? template.Content.ChildNodes : element.ChildNodes;
}
