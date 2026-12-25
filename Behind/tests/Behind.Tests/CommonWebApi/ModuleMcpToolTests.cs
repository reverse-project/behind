using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;
using Behind.Common.WebApi.Mcp;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Routing.Patterns;
using Json.Schema;

namespace Behind.Tests.CommonWebApi;

public sealed class ModuleMcpToolTests
{
    public sealed record NestedRequest(string Name, NestedRequest? Child = null);

    private static ModuleMcpTool Tool()
    {
        var route = RoutePatternFactory.Parse("/module/documents/{**path}");
        return new ModuleMcpTool("module_post_documents_by_path", "Save a document", "POST",
            "/module/documents/{path}", route.Parameters,
            [
                new() { Name = "path", Type = typeof(string), Source = BindingSource.Path, IsRequired = true },
                new() { Name = "published", Type = typeof(bool), Source = BindingSource.Query },
                new() { Name = "request", Type = typeof(NestedRequest), Source = BindingSource.Body, IsRequired = true }
            ], new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() });
    }

    [Fact]
    public void NestedBodyReferencesResolveWithinTheToolInputSchema()
    {
        var schema = Tool().Definition()["inputSchema"]!;
        Assert.Contains("body", schema["required"]!.AsArray().Select(value => value!.GetValue<string>()));
        var validator = JsonSchemaTestHelper.FromText(schema.ToJsonString());
        Assert.True(validator.Evaluate(JsonNode.Parse("""
            {"route":{"path":"guide"},"body":{"name":"root","child":{"name":"child"}}}
            """)).IsValid);
        Assert.False(validator.Evaluate(JsonNode.Parse("""
            {"route":{"path":"guide"},"body":{"name":"root","child":{"name":42}}}
            """)).IsValid);
    }

    [Theory]
    [InlineData("guide/start", true)]
    [InlineData("guide/../mcp", false)]
    [InlineData("guide/%2e%2e/mcp", false)]
    [InlineData("guide?target=/mcp", false)]
    [InlineData("{path}", false)]
    public void CatchAllRoutesPreserveSafeSubpathsAndTypedQueryValues(string path, bool valid)
    {
        using var arguments = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            route = new { path }, query = new { published = true }, body = new { name = "Document" }
        }));
        var bound = Tool().Bind(arguments.RootElement);
        Assert.Equal(valid, bound.Match(() => false, _ => true));
        if (valid)
        {
            var request = bound.Match(() => throw new InvalidOperationException(), value => value);
            Assert.Equal("/module/documents/" + path, request["path"]!.GetValue<string>());
            Assert.Equal("true", request["query"]!["published"]!.GetValue<string>());
            Assert.Equal("Document", request["body"]!["name"]!.GetValue<string>());
        }
    }

    [Fact]
    public void DefinitionMarksGetReadOnlyAndBindingRejectsUnknownOrMalformedGroups()
    {
        var tool = Tool();
        var definition = tool.Definition();
        Assert.False(definition["annotations"]!["readOnlyHint"]!.GetValue<bool>());
        Assert.False(definition["inputSchema"]!["additionalProperties"]!.GetValue<bool>());

        using var unknown = JsonDocument.Parse("""{"extra":{},"route":{"path":"guide"},"body":{"name":"Document"}}""");
        Assert.True(tool.Bind(unknown.RootElement).IsNone());
        using var malformed = JsonDocument.Parse("""{"route":{"path":42},"body":{"name":"Document"}}""");
        Assert.True(tool.Bind(malformed.RootElement).IsNone());
        using var missingBody = JsonDocument.Parse("""{"route":{"path":"guide"}}""");
        Assert.True(tool.Bind(missingBody.RootElement).IsNone());
    }

    [Fact]
    public void BindingAllowsOmittedOptionalQueryAndPreservesBodylessAndScalarQueryValues()
    {
        using var omittedQuery = JsonDocument.Parse("""{"route":{"path":"guide"},"body":{"name":"Document"}}""");
        var bound = Tool().Bind(omittedQuery.RootElement);
        Assert.True(bound.Match(() => false, request =>
            request["path"]!.GetValue<string>() == "/module/documents/guide"
            && request["query"]!.AsObject().Count == 0
            && request["body"]!["name"]!.GetValue<string>() == "Document"));

        using var scalarQuery = JsonDocument.Parse("""
            {"route":{"path":"guide"},"query":{"published":false},"body":{"name":"Document"}}
            """);
        var scalarBound = Tool().Bind(scalarQuery.RootElement);
        Assert.True(scalarBound.Match(() => false, request =>
            request["query"]!["published"]!.GetValue<string>() == "false"));
    }

    [Fact]
    public void BindingRejectsMissingRequiredRouteAndNonScalarQueryValues()
    {
        using var missingRoute = JsonDocument.Parse("""{"body":{"name":"Document"}}""");
        Assert.True(Tool().Bind(missingRoute.RootElement).IsNone());

        foreach (var query in new[] { """{"published":null}""", """{"published":{}}""", """{"published":[]}""" })
        {
            using var invalid = JsonDocument.Parse(
                """{"route":{"path":"guide"},"query":""" + query + ""","body":{"name":"Document"}}""");
            Assert.True(Tool().Bind(invalid.RootElement).IsNone());
        }
    }

    [Fact]
    public void BindingRejectsNullAndNonObjectArgumentsOrGroups()
    {
        foreach (var json in new[] { "null", "[]", "\"text\"", "42" })
        {
            using var invalid = JsonDocument.Parse(json);
            Assert.True(Tool().Bind(invalid.RootElement).IsNone());
        }

        foreach (var json in new[]
                 {
                     """{"route":null,"body":{"name":"Document"}}""",
                     """{"query":null,"route":{"path":"guide"},"body":{"name":"Document"}}"""
                 })
        {
            using var invalid = JsonDocument.Parse(json);
            Assert.True(Tool().Bind(invalid.RootElement).IsNone());
        }

        using var nullBody = JsonDocument.Parse("""{"route":{"path":"guide"},"body":null}""");
        var bound = Tool().Bind(nullBody.RootElement);
        Assert.True(bound.Match(() => false, request => request.ContainsKey("body") && request["body"] is null));
    }

    [Fact]
    public void BindingRejectsGroupsWithoutMatchingParametersAndAppliesOptionalRouteDefaults()
    {
        var route = RoutePatternFactory.Parse("/module/items/{id=42}");
        var optionalRoute = new ModuleMcpTool("module_get_items_by_id", "Read an item", "GET",
            "/module/items/{id}", route.Parameters,
            [new() { Name = "id", Type = typeof(int), Source = BindingSource.Path }],
            new JsonSerializerOptions(JsonSerializerDefaults.Web) { TypeInfoResolver = new DefaultJsonTypeInfoResolver() });
        using var noArguments = JsonDocument.Parse("{}");
        var defaulted = optionalRoute.Bind(noArguments.RootElement);
        Assert.True(defaulted.Match(() => false, request =>
            request["path"]!.GetValue<string>() == "/module/items/42"
            && request["query"]!.AsObject().Count == 0
            && !request.ContainsKey("body")));
        Assert.True(optionalRoute.Definition()["annotations"]!["readOnlyHint"]!.GetValue<bool>());

        var bodyOnly = new ModuleMcpTool("module_post_documents", "Save a document", "POST",
            "/module/documents", [], [], Tool().Serialization);
        using var routeWithoutParameters = JsonDocument.Parse("""{"route":{}}""");
        Assert.True(bodyOnly.Bind(routeWithoutParameters.RootElement).IsNone());
        using var unexpectedBody = JsonDocument.Parse("""{"body":{}}""");
        Assert.True(bodyOnly.Bind(unexpectedBody.RootElement).IsNone());
    }
}
