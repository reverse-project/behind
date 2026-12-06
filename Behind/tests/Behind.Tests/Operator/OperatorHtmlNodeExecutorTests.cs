using System.Collections.Immutable;
using Behind.Common;
using Behind.Operator.Common;
using Behind.Operator.Domain;
using Microsoft.Extensions.Logging.Abstractions;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorHtmlNodeExecutorTests
{
    [Theory]
    [InlineData("")]
    [InlineData(".execution")]
    public async Task ParsesHtml5WithDecodedTextAndImplicitElements(string suffix)
    {
        var root = Assert.IsType<OperatorObject>((await Execute("<p title='a &amp; b'>Hello <b>world</b><!--x-->", suffix))["result"]);
        Assert.Equal(new OperatorText("html"), root.Values["name"]);
        var body = Element(root, "body");
        var paragraph = Element(body, "p");
        var attribute = Assert.IsType<OperatorObject>(Assert.Single(Assert.IsType<OperatorList>(paragraph.Values["attributes"]).Values));
        Assert.Equal(new OperatorText("title"), attribute.Values["name"]);
        Assert.Equal(new OperatorText("a & b"), attribute.Values["value"]);
        var children = Assert.IsType<OperatorList>(paragraph.Values["children"]).Values;
        Assert.Equal(new OperatorText("Hello "), children[0]);
        Assert.Equal(new OperatorText("world"), Assert.Single(Assert.IsType<OperatorList>(Element(paragraph, "b").Values["children"]).Values));
        Assert.Equal(new OperatorText("x"), Assert.IsType<OperatorObject>(children[2]).Values["comment"]);
    }

    [Fact]
    public async Task PreservesTemplateContentsAndDoesNotResolveExternalResources()
    {
        var root = Assert.IsType<OperatorObject>((await Execute(
            "<template><span>inside</span></template><img src='http://127.0.0.1:1/a'><script>unsafe()</script>"))["result"]);
        var template = Element(Element(root, "head"), "template");
        Assert.Equal(new OperatorText("inside"), Assert.Single(Assert.IsType<OperatorList>(Element(template, "span").Values["children"]).Values));
        var body = Element(root, "body");
        Assert.Equal(new OperatorText("img"), Element(body, "img").Values["name"]);
        Assert.Equal(new OperatorText("unsafe()"), Assert.Single(Assert.IsType<OperatorList>(Element(body, "script").Values["children"]).Values));
    }

    [Fact]
    public async Task PreservesForeignElementNamespaces()
    {
        var root = Assert.IsType<OperatorObject>((await Execute("<svg><title>icon</title></svg>"))["result"]);
        var svg = Element(Element(root, "body"), "svg");
        Assert.Equal(new OperatorText("http://www.w3.org/2000/svg"), svg.Values["namespace"]);
        Assert.Equal(new OperatorText("http://www.w3.org/2000/svg"), Element(svg, "title").Values["namespace"]);
    }

    [Fact]
    public async Task RunsHtmlParserInGraph()
    {
        var executors = OperatorBuiltInNodeExecutors.CreateAll();
        var executor = executors.Single(item => item.Capability.Reference.Key == "operator.transform.parse-html.execution");
        var id = Guid.NewGuid();
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "HTML",
            [new OperatorNode(id, "Parse", executor.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                .Add("value", new OperatorLiteralInput(new OperatorText("<p>Hello</p>"))), None)],
            [], [], [], OperatorErrorPolicy.Stop, None);
        var engine = new OperatorExecutionEngine(executors, new AllowExecution(), NullLogger<OperatorExecutionEngine>.Instance);
        var result = await engine.ExecuteAsync(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph, [],
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "html", DateTimeOffset.UtcNow),
            ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Console);
        var run = result.Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value.Root.Run);
        Assert.True(run.Status == OperatorRunStatus.Succeeded,
            run.Diagnostic.Match(() => "No diagnostic", value => $"{value.Code}: {value.Reason}"));
        Assert.IsType<OperatorObject>(Assert.Single(run.Outcomes).Outputs["result"]);
    }

    [Fact]
    public async Task RejectsExcessiveDepthItemsAndTextAndHonorsCancellation()
    {
        var depth = new OperatorBuiltInNodeConfiguration { MaximumStructuredDataDepth = 3 };
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("<div><span>x</span></div>", configuration: depth));
        Assert.Equal("operator.resource.limit", error.Code);
        var items = new OperatorBuiltInNodeConfiguration
        {
            MaximumListItems = 4, MaximumGeneratorItems = 4, MaximumRegexItems = 4,
            MaximumTemplateValues = 4, MaximumTemplateExpansions = 4, MaximumCalculationVariables = 4
        };
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("<p>one</p><p>two</p>", configuration: items));
        Assert.Equal("operator.resource.limit", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute("</p></p></p></p></p>", configuration: items));
        Assert.Equal("operator.resource.limit", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(
            new string('x', 1_000_001)));
        Assert.Equal("operator.resource.limit", error.Code);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Execute("<p>x</p>", cancellationToken: cancellation.Token));
    }

    [Fact]
    public async Task EnforcesExactItemLimitForWideTrees()
    {
        var settings = new OperatorBuiltInNodeConfiguration
        {
            MaximumListItems = 10, MaximumGeneratorItems = 10, MaximumRegexItems = 10,
            MaximumTemplateValues = 10, MaximumTemplateExpansions = 10, MaximumCalculationVariables = 10
        };
        var root = Assert.IsType<OperatorObject>((await Execute(string.Concat(Enumerable.Repeat("<br>", 7)),
            configuration: settings))["result"]);
        var children = Assert.IsType<OperatorList>(Element(root, "body").Values["children"]).Values;
        Assert.Equal(7, children.Length);
        Assert.All(children, child => Assert.Equal(new OperatorText("br"), Assert.IsType<OperatorObject>(child).Values["name"]));

        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute(string.Concat(Enumerable.Repeat("<br>", 8)), configuration: settings));
        Assert.Equal("operator.resource.limit", error.Code);
    }

    private static OperatorObject Element(OperatorObject parent, string name) =>
        Assert.IsType<OperatorObject>(Assert.Single(Assert.IsType<OperatorList>(parent.Values["children"]).Values,
            value => value is OperatorObject item && item.Values.TryGetValue("name", out var actual)
                && actual == new OperatorText(name)));

    private static async Task<ImmutableDictionary<string, OperatorValue>> Execute(
        string html, string suffix = "", OperatorBuiltInNodeConfiguration? configuration = null,
        CancellationToken cancellationToken = default)
    {
        var executor = OperatorBuiltInNodeExecutors.CreateAll(configuration: configuration ?? new OperatorBuiltInNodeConfiguration())
            .Single(item => item.Capability.Reference.Key == "operator.transform.parse-html" + suffix);
        var id = Guid.NewGuid();
        var execution = new OperatorNodeExecution(new OperatorNodeAddress([], id),
            new OperatorExecutionNode(id, "test", executor.Capability.Reference),
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "test", DateTimeOffset.UtcNow),
            ImmutableDictionary<string, OperatorValue>.Empty.Add("value", new OperatorText(html)), "test");
        return (await executor.ExecuteAsync(execution, cancellationToken))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), result => result);
    }

    private sealed class AllowExecution : IOperatorExecutionAuthorization
    {
        public ValueTask<Validation<ValueTuple>> ValidateAsync(
            OperatorCapability capability, OperatorRunContext context, CancellationToken cancellationToken) =>
            new(Valid(new ValueTuple()));
    }
}
