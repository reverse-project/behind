using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Core.Common.Configuration;
using Behind.Core.WebApi.Mcp;
using Behind.Common.WebApi.Mcp;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Behind.Tests.CoreWebApi.Mcp;

public sealed class McpServerTests
{
    private static DefaultHttpContext Request(string json)
    {
        var context = new DefaultHttpContext();
        context.Request.ContentType = "application/json";
        context.Request.Headers.Accept = "application/json, text/event-stream";
        context.Request.Body = new MemoryStream(Encoding.UTF8.GetBytes(json));
        return context;
    }

    private static McpServer Server(IMcpRequestDispatcher dispatcher, int maximumBytes = 1048576)
    {
        var options = Substitute.For<IOptionsMonitor<McpConfiguration>>();
        options.CurrentValue.Returns(new McpConfiguration { MaxRequestBytes = maximumBytes });
        var modules = Substitute.For<IModuleMcpToolCatalog>();
        modules.List().Returns(Array.Empty<ModuleMcpTool>());
        return new McpServer(dispatcher, modules, options, NullLogger<McpServer>.Instance);
    }

    private static JsonObject Body(IResult result) =>
        Assert.IsType<JsonHttpResult<JsonObject>>(result).Value!;

    [Fact]
    public async Task Initialize_NegotiatesVersionAndAdvertisesOnlyImplementedCapabilities()
    {
        var result = await Server(Substitute.For<IMcpRequestDispatcher>()).Handle(Request("""
            {"jsonrpc":"2.0","id":"init","method":"initialize","params":{
              "protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}
            """), default);
        var response = Body(result);
        Assert.Equal("init", response["id"]!.GetValue<string>());
        Assert.Equal("2025-06-18", response["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.Single(response["result"]!["capabilities"]!.AsObject());
        Assert.NotNull(response["result"]!["capabilities"]!["tools"]);
        Assert.False(response.ContainsKey("error"));
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"api_request","arguments":{"method":"GET","path":"/news","query":{"page":1}}}}""", -32602)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"missing"}}""", -32602)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"missing"}""", -32601)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"ping","method":"tools/call"}""", -32600)]
    [InlineData("""{"jsonrpc":"1.0","id":1,"method":"ping"}""", -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"ping","params":[]}""", -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":true,"method":"ping"}""", -32600)]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"ping","params":{"nested":{"value":1,"value":2}}}""", -32600)]
    [InlineData("""{"jsonrpc":"2.0","method":"tools/call","params":{"name":"api_request","arguments":{"method":"POST","path":"/news"}}}""", -32600)]
    [InlineData("""[{"jsonrpc":"2.0","id":1,"method":"ping"}]""", -32600)]
    [InlineData("{", -32700)]
    public async Task InvalidMessages_NeverDispatchCommands(string json, int error)
    {
        var dispatcher = Substitute.For<IMcpRequestDispatcher>();
        var result = await Server(dispatcher).Handle(Request(json), default);
        Assert.Equal(error, Body(result)["error"]!["code"]!.GetValue<int>());
        await dispatcher.DidNotReceiveWithAnyArgs().Dispatch(default!, default, default);
    }

    [Fact]
    public async Task RequestNegotiation_RequiresJsonAndBothAcceptedResponseFormats()
    {
        var server = Server(Substitute.For<IMcpRequestDispatcher>());
        var context = Request("""{"jsonrpc":"2.0","id":1,"method":"ping"}""");
        context.Request.ContentType = "text/plain";
        Assert.Equal(415, Assert.IsType<StatusCodeHttpResult>(
            await server.Handle(context, default)).StatusCode);

        context.Request.ContentType = "application/json";
        foreach (var accept in new[]
        {
            "application/json",
            "application/json;q=0, text/event-stream",
            "application/json, text/event-stream;q=0",
            "not a media type"
        })
        {
            context.Request.Headers.Accept = accept;
            Assert.Equal(406, Assert.IsType<StatusCodeHttpResult>(
                await server.Handle(context, default)).StatusCode);
        }
    }

    [Fact]
    public async Task ProtocolHeader_RejectsDuplicatesAndAcceptsSupportedVersions()
    {
        var server = Server(Substitute.For<IMcpRequestDispatcher>());
        var context = Request("""{"jsonrpc":"2.0","id":1,"method":"ping"}""");
        context.Request.Headers["MCP-Protocol-Version"] = new[] { "2025-11-25", "2025-06-18" };
        Assert.Equal(400, Assert.IsType<JsonHttpResult<JsonObject>>(
            await server.Handle(context, default)).StatusCode);

        context.Request.Headers["MCP-Protocol-Version"] = "2025-06-18";
        Assert.Equal("2.0", Body(await server.Handle(context, default))["jsonrpc"]!.GetValue<string>());
    }

    [Fact]
    public async Task DeclaredRequestLength_IsRejectedBeforeReadingTheBody()
    {
        var context = Request("""{"jsonrpc":"2.0","id":1,"method":"ping"}""");
        context.Request.ContentLength = 100;
        var result = await Server(Substitute.For<IMcpRequestDispatcher>(), 8).Handle(context, default);
        Assert.Equal(413, Assert.IsType<StatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task Initialize_RejectsMissingFieldsAndFallsBackForUnknownProtocolVersions()
    {
        var server = Server(Substitute.For<IMcpRequestDispatcher>());
        var invalid = Body(await server.Handle(Request("""
            {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18"}}
            """), default));
        Assert.Equal(-32602, invalid["error"]!["code"]!.GetValue<int>());

        var fallback = Body(await server.Handle(Request("""
            {"jsonrpc":"2.0","id":2,"method":"initialize","params":{
              "protocolVersion":"future-version","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}
            """), default));
        Assert.Equal(McpServer.ProtocolVersion, fallback["result"]!["protocolVersion"]!.GetValue<string>());
    }

    [Fact]
    public async Task ToolCall_PreservesNumericIdsAndSurfacesForbiddenOperationsAsToolErrors()
    {
        var dispatcher = Substitute.For<IMcpRequestDispatcher>();
        dispatcher.Dispatch(default!, default, default).ReturnsForAnyArgs(call =>
        {
            Assert.Equal("/news", call.Arg<JsonElement>().GetProperty("path").GetString());
            return new McpApiResponse(403, "Forbidden");
        });
        var context = Request("""
            {"jsonrpc":"2.0","id":42,"method":"tools/call","params":{"name":"api_request",
              "arguments":{"method":"POST","path":"/news","body":{"title":"Example"}}}}
            """);
        var result = await Server(dispatcher).Handle(context, default);
        var response = Body(result);
        Assert.Equal(42, response["id"]!.GetValue<int>());
        Assert.True(response["result"]!["isError"]!.GetValue<bool>());
        using var text = JsonDocument.Parse(response["result"]!["content"]![0]!["text"]!.GetValue<string>());
        Assert.Equal(403, text.RootElement.GetProperty("status").GetInt32());
        await dispatcher.Received(1).Dispatch(context, Arg.Any<JsonElement>(), default);
    }

    [Fact]
    public async Task ApiRequest_AcceptsRouteQueryAndBodyAndReturnsSuccessfulToolResult()
    {
        var dispatcher = Substitute.For<IMcpRequestDispatcher>();
        dispatcher.Dispatch(default!, default, default).ReturnsForAnyArgs(call =>
        {
            var arguments = call.Arg<JsonElement>();
            Assert.Equal("POST", arguments.GetProperty("method").GetString());
            Assert.Equal("/news", arguments.GetProperty("path").GetString());
            Assert.Equal("mcp", arguments.GetProperty("query").GetProperty("source").GetString());
            Assert.Equal("Example", arguments.GetProperty("body").GetProperty("title").GetString());
            return new McpApiResponse(201, """{"saved":true}""");
        });
        var context = Request("""
            {"jsonrpc":"2.0","id":"save","method":"tools/call","params":{"name":"api_request",
              "arguments":{"method":"POST","path":"/news","query":{"source":"mcp"},"body":{"title":"Example"}}}}
            """);

        var response = Body(await Server(dispatcher).Handle(context, default));
        Assert.Equal("save", response["id"]!.GetValue<string>());
        Assert.False(response["result"]!["isError"]!.GetValue<bool>());
        using var text = JsonDocument.Parse(response["result"]!["content"]![0]!["text"]!.GetValue<string>());
        Assert.Equal(201, text.RootElement.GetProperty("status").GetInt32());
        Assert.Equal("""{"saved":true}""", text.RootElement.GetProperty("body").GetString());
        Assert.Single(dispatcher.ReceivedCalls());
    }

    [Theory]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"api_request"}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"api_request","arguments":null}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"api_request","arguments":[]}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"api_request","arguments":{"path":"/news"}}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"api_request","arguments":{"method":42,"path":"/news"}}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"api_request","arguments":{"method":"HEAD","path":"/news"}}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"api_request","arguments":{"method":"GET"}}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"api_request","arguments":{"method":"GET","path":" "}}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"api_request","arguments":{"method":"GET","path":"/news","extra":true}}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"api_request","arguments":{"method":"GET","path":"/news","query":[]}}}""")]
    [InlineData("""{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"api_request","arguments":{"method":"GET","path":"/news","query":{"page":1}}}}""")]
    public async Task ApiRequest_RejectsMissingOrInvalidArgumentsWithoutDispatch(string json)
    {
        var dispatcher = Substitute.For<IMcpRequestDispatcher>();
        var response = Body(await Server(dispatcher).Handle(Request(json), default));
        Assert.Equal(-32602, response["error"]!["code"]!.GetValue<int>());
        await dispatcher.DidNotReceiveWithAnyArgs().Dispatch(default!, default, default);
    }

    [Fact]
    public async Task ApiSchema_AllowsNoArgumentsAndRejectsNonemptyArguments()
    {
        var dispatcher = Substitute.For<IMcpRequestDispatcher>();
        dispatcher.Dispatch(default!, default, default).ReturnsForAnyArgs(call =>
        {
            Assert.Equal("/openapi/v1.json", call.Arg<JsonElement>().GetProperty("path").GetString());
            return new McpApiResponse(200, "{}");
        });
        var server = Server(dispatcher);
        var valid = Body(await server.Handle(Request("""
            {"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"api_schema","arguments":{}}}
            """), default));
        Assert.False(valid["result"]!["isError"]!.GetValue<bool>());

        var invalid = Body(await server.Handle(Request("""
            {"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"api_schema","arguments":{"unexpected":true}}}
            """), default));
        Assert.Equal(-32602, invalid["error"]!["code"]!.GetValue<int>());
        Assert.Single(dispatcher.ReceivedCalls());
    }

    [Fact]
    public async Task ToolCall_ReportsMissingNamesAndUnknownTools()
    {
        var server = Server(Substitute.For<IMcpRequestDispatcher>());
        foreach (var json in new[]
        {
            """{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{}}""",
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":42}}""",
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"disabled"}}"""
        })
        {
            var response = Body(await server.Handle(Request(json), default));
            Assert.Equal(-32602, response["error"]!["code"]!.GetValue<int>());
        }
    }

    [Fact]
    public async Task ToolCall_PropagatesDispatcherExceptions()
    {
        var dispatcher = Substitute.For<IMcpRequestDispatcher>();
        dispatcher.Dispatch(Arg.Any<HttpContext>(), Arg.Any<JsonElement>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<McpApiResponse>(new InvalidOperationException("dispatcher failed")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Server(dispatcher).Handle(Request("""
            {"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"api_request",
              "arguments":{"method":"GET","path":"/news"}}}
            """), default));
    }

    [Fact]
    public async Task Notifications_AreAcceptedWithoutDispatching()
    {
        var dispatcher = Substitute.For<IMcpRequestDispatcher>();
        var result = await Server(dispatcher).Handle(
            Request("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""), default);
        Assert.Equal(202, Assert.IsType<Accepted>(result).StatusCode);
        await dispatcher.DidNotReceiveWithAnyArgs().Dispatch(default!, default, default);
    }

    [Fact]
    public async Task PingAndToolListReturnJsonRpcResponsesWithoutDispatch()
    {
        var dispatcher = Substitute.For<IMcpRequestDispatcher>();
        var server = Server(dispatcher);
        var ping = Body(await server.Handle(Request("""
            {"jsonrpc":"2.0","id":"ping","method":"ping"}
            """), default));
        Assert.Equal("ping", ping["id"]!.GetValue<string>());
        Assert.Empty(ping["result"]!.AsObject());

        var list = Body(await server.Handle(Request("""
            {"jsonrpc":"2.0","id":7,"method":"tools/list","params":{}}
            """), default));
        var names = list["result"]!["tools"]!.AsArray()
            .Select(tool => tool!["name"]!.GetValue<string>());
        Assert.Equal(["api_schema", "api_request"], names);
        await dispatcher.DidNotReceiveWithAnyArgs().Dispatch(default!, default, default);
    }

    [Fact]
    public async Task RequestLimits_ApplyToBodiesWithoutContentLength()
    {
        var dispatcher = Substitute.For<IMcpRequestDispatcher>();
        var result = await Server(dispatcher, 8).Handle(
            Request("""{"jsonrpc":"2.0","id":1,"method":"ping"}"""), default);
        Assert.Equal(413, Assert.IsType<StatusCodeHttpResult>(result).StatusCode);
        await dispatcher.DidNotReceiveWithAnyArgs().Dispatch(default!, default, default);
    }

    [Fact]
    public async Task UnsupportedTransportHeaders_AreRejected()
    {
        var context = Request("""{"jsonrpc":"2.0","id":1,"method":"ping"}""");
        context.Request.Headers.Accept = "application/json";
        Assert.Equal(406, Assert.IsType<StatusCodeHttpResult>(
            await Server(Substitute.For<IMcpRequestDispatcher>()).Handle(context, default)).StatusCode);
        context.Request.Headers.Accept = "application/json, text/event-stream";
        context.Request.Headers["MCP-Protocol-Version"] = "unsupported";
        Assert.Equal(400, Assert.IsType<JsonHttpResult<JsonObject>>(
            await Server(Substitute.For<IMcpRequestDispatcher>()).Handle(context, default)).StatusCode);
    }

    [Theory]
    [InlineData("/news", true)]
    [InlineData("/users", true)]
    [InlineData("/sport/teams", true)]
    [InlineData("https://example.com/news", false)]
    [InlineData("//example.com/news", false)]
    [InlineData("/news/../mcp", false)]
    [InlineData("/news/./item", false)]
    [InlineData("/news\\item", false)]
    [InlineData("/news#section", false)]
    [InlineData("/%6dcp", false)]
    [InlineData("/news?path=/mcp", false)]
    [InlineData("/MCP", false)]
    [InlineData("/service-users/123/rotate", false)]
    [InlineData("/session/elevate/developer", false)]
    [InlineData("/users/123/impersonate", false)]
    [InlineData("/users/123/impersonate/", false)]
    [InlineData("/users/123/impersonate///", false)]
    [InlineData("/users/123/sign/out/", false)]
    public void DispatchPaths_CannotEscapeTheLocalApplicationOrIssueInteractiveCredentials(string path, bool allowed) =>
        Assert.Equal(allowed, McpRequestDispatcher.IsAllowedPath(path));
}
