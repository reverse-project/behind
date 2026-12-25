using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Modules;
using Behind.Common.WebApi.Mcp;
using Behind.Common.WebApi.Infrastructure.Localization;
using Behind.Common.WebApi.Infrastructure.StaticFiles;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.Commands;
using Behind.Core.Database.Queries;
using Behind.Core.Domain;
using Behind.Core.WebApi;
using Behind.Core.WebApi.Authorization;
using Behind.Core.WebApi.Endpoints;
using Behind.Core.WebApi.Mcp;
using Behind.Core.WebApi.Middleware;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Behind.Tests.CoreWebApi.Mcp;

public sealed class McpPipelineTests
{
    [Theory]
    [InlineData(302, "application/json", "{}", false, 403)]
    [InlineData(200, "application/json", "{}", true, 403)]
    [InlineData(200, "text/plain", "text", false, 415)]
    [InlineData(200, null, "text", false, 415)]
    [InlineData(400, "application/problem+json", "{}", false, 400)]
    [InlineData(204, null, "", false, 204)]
    public async Task DispatcherRestrictsInteractiveAndNonJsonResponses(
        int status, string? contentType, string body, bool cookie, int expected)
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var accessor = Substitute.For<IHttpContextAccessor>();
        var previous = new DefaultHttpContext();
        accessor.HttpContext = previous;
        var options = Substitute.For<IOptionsMonitor<McpConfiguration>>();
        options.CurrentValue.Returns(new McpConfiguration { MaxResponseBytes = 1024 });
        var dispatcher = new McpRequestDispatcher(
            services.GetRequiredService<IServiceScopeFactory>(), accessor, options, NullLogger<McpRequestDispatcher>.Instance);
        var caller = new DefaultHttpContext();
        caller.Features.Set(ServiceUserIdentity.Create(
            new ServiceUserEntry(Guid.NewGuid(), 1, new ServiceUser("test", "", true)), DateTimeOffset.UtcNow));
        caller.Features.Set(new McpPipeline(async inner =>
        {
            Assert.Same(inner, accessor.HttpContext);
            Assert.Equal("POST", inner.Request.Method);
            Assert.Equal("/news", inner.Request.Path.Value);
            Assert.Equal("2", inner.Request.Query["page"].ToString());
            Assert.Equal("application/json", inner.Request.ContentType);
            using var reader = new StreamReader(inner.Request.Body, leaveOpen: true);
            Assert.Equal("{\"name\":\"test\"}", await reader.ReadToEndAsync());
            inner.Response.StatusCode = status;
            inner.Response.ContentType = contentType;
            if (cookie)
            {
                inner.Response.Headers.SetCookie = "session=value";
            }
            if (body.Length != 0)
            {
                await inner.Response.WriteAsync(body);
            }
        }));
        using var arguments = JsonDocument.Parse("""{"method":"POST","path":"/news","query":{"page":"2"},"body":{"name":"test"}}""");

        var result = await dispatcher.Dispatch(caller, arguments.RootElement, default);

        Assert.Equal(expected, result.Status);
        if (expected is 204 or 400)
        {
            Assert.Equal(body, result.Body);
        }
        Assert.Same(previous, accessor.HttpContext);
    }

    [Fact]
    public async Task DispatcherPropagatesCancellationAndRestoresContextAfterFailures()
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        var accessor = Substitute.For<IHttpContextAccessor>();
        var previous = new DefaultHttpContext();
        accessor.HttpContext = previous;
        var options = Substitute.For<IOptionsMonitor<McpConfiguration>>();
        options.CurrentValue.Returns(new McpConfiguration { MaxResponseBytes = 1024 });
        var dispatcher = new McpRequestDispatcher(
            services.GetRequiredService<IServiceScopeFactory>(), accessor, options, NullLogger<McpRequestDispatcher>.Instance);
        var caller = new DefaultHttpContext();
        caller.Features.Set(ServiceUserIdentity.Create(
            new ServiceUserEntry(Guid.NewGuid(), 1, new ServiceUser("test", "", true)), DateTimeOffset.UtcNow));
        using var arguments = JsonDocument.Parse("""{"method":"GET","path":"/news"}""");
        caller.Features.Set(new McpPipeline(_ => throw new InvalidOperationException("test failure")));
        var failure = await dispatcher.Dispatch(caller, arguments.RootElement, default);
        Assert.Equal(500, failure.Status);
        Assert.DoesNotContain("test failure", failure.Body);
        Assert.Same(previous, accessor.HttpContext);
        caller.Features.Set(new McpPipeline(_ => throw new OperationCanceledException()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => dispatcher.Dispatch(caller, arguments.RootElement, default));
        Assert.Same(previous, accessor.HttpContext);
    }

    [Fact]
    public async Task HttpRequestsUseIndependentLiveAccessAndRevocableCredentials()
    {
        using var bed = new NewsTestBed();
        ServiceUserCredential credential;
        await using (var context = bed.Write())
        {
            await context.EnsureBuiltInRolesAsync(BuiltInAccessPersistence.Core);
            credential = (await new ServiceUserStore(context, TimeProvider.System).Create("agent", default))
                .Match(() => throw new InvalidOperationException(), value => value);
        }

        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<AbstractCoreContext>(_ => bed.Read());
        builder.Services.AddScoped<IServiceUserStore, ServiceUserStore>();
        builder.Services.AddScoped<IAccessQueries, AccessQueries>();
        builder.Services.AddScoped<IUserSettingQueries, UserSettingQueries>();
        builder.Services.AddSingleton(new LocaleCatalog(EmbeddedFrontend.CreateFileProvider(builder.Environment.WebRootPath)));
        builder.Services.AddScoped<SessionQueries>();
        builder.Services.AddScoped<ISessionQueries, McpSessionQueries>();
        builder.Services.AddScoped<IMcpServer, McpServer>();
        builder.Services.AddScoped<IModuleMcpToolCatalog, ModuleMcpToolCatalog>();
        builder.Services.AddSingleton(ModuleCatalog.Empty);
        builder.Services.AddSingleton<ModuleAvailability>();
        builder.Services.AddScoped<IMcpRequestDispatcher, McpRequestDispatcher>();
        builder.Services.AddOpenApi();
        var mcpOptions = Substitute.For<IOptionsMonitor<McpConfiguration>>();
        mcpOptions.CurrentValue.Returns(new McpConfiguration { Enabled = true, MaxResponseBytes = 1024 });
        var accountOptions = Substitute.For<IOptionsMonitor<AccountsConfiguration>>();
        accountOptions.CurrentValue.Returns(new AccountsConfiguration { ServiceUser = true });
        builder.Services.AddSingleton(mcpOptions);
        builder.Services.AddSingleton(accountOptions);
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
        builder.Services.AddAuthorization(options => options.AddPolicy("test-write",
            policy => policy.RequireAuthenticatedUser().AddRequirements(new GrantRequirement("News.Write"))));
        builder.Services.AddScoped<IAuthorizationHandler, GrantAuthorizationHandler>();
        await using var app = builder.Build();
        app.UseMiddleware<McpMiddleware>();
        app.UseRouting();
        app.UseAuthentication();
        app.UseSessionValidation();
        app.UseAuthorization();
        app.MapOpenApi();
        app.MapPost("/mcp", (HttpContext context, IMcpServer server, CancellationToken token) => server.Handle(context, token));
        var executed = 0;
        app.MapPost("/test/command", async (HttpContext context, ISessionQueries sessions) =>
        {
            Interlocked.Increment(ref executed);
            var current = (await context.FindCurrentSession(sessions))
                .Match(() => throw new InvalidOperationException(), value => value);
            return TypedResults.Json(new
            {
                userId = current.UserId,
                serviceId = context.User.FindFirst("service_user_id")!.Value,
                locale = context.Request.Headers["X-Content-Locale"].ToString(),
                query = context.Request.Query["page"].ToString(),
                authorization = context.Request.Headers.Authorization.ToString()
            });
        }).RequireAuthorization("test-write");
        app.MapGet("/test/large", () => TypedResults.Json(new { text = new string('x', 1025) }));
        await app.StartAsync();
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.Single()) };
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credential.ApiKey);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/event-stream");
        client.DefaultRequestHeaders.Add("X-Content-Locale", "en-US");

        mcpOptions.CurrentValue.Returns(new McpConfiguration { Enabled = true });
        using (var schema = await client.PostAsJsonAsync("/mcp", new
        {
            jsonrpc = "2.0", id = "schema", method = "tools/call",
            @params = new { name = "api_schema" }
        }))
        {
            Assert.Equal(HttpStatusCode.OK, schema.StatusCode);
            using var json = JsonDocument.Parse(await schema.Content.ReadAsStringAsync());
            var result = json.RootElement.GetProperty("result");
            Assert.False(result.GetProperty("isError").GetBoolean());
            using var text = JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!);
            Assert.Equal(200, text.RootElement.GetProperty("status").GetInt32());
            using var document = JsonDocument.Parse(text.RootElement.GetProperty("body").GetString()!);
            Assert.True(document.RootElement.GetProperty("paths").TryGetProperty("/test/command", out _));
        }
        mcpOptions.CurrentValue.Returns(new McpConfiguration { Enabled = true, MaxResponseBytes = 1024 });

        var message = new
        {
            jsonrpc = "2.0", id = 1, method = "tools/call",
            @params = new { name = "api_request", arguments = new { method = "POST", path = "/test/command", query = new { page = "2" } } }
        };
        using (var denied = await client.PostAsJsonAsync("/mcp", message))
        {
            Assert.Equal(HttpStatusCode.OK, denied.StatusCode);
            using var json = JsonDocument.Parse(await denied.Content.ReadAsStringAsync());
            Assert.True(json.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
            Assert.Equal(0, executed);
        }

        await using (var context = bed.Write())
        {
            await new AccessCommands(context).SetUserAccess(credential.User.Id, [BuiltInAccessPersistence.Users.Id],
                new AccessSelection(["News.Write"], []), default);
        }
        using (var allowed = await client.PostAsJsonAsync("/mcp", message))
        {
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
            using var json = JsonDocument.Parse(await allowed.Content.ReadAsStringAsync());
            var result = json.RootElement.GetProperty("result");
            Assert.False(result.GetProperty("isError").GetBoolean());
            using var text = JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!);
            Assert.Equal(200, text.RootElement.GetProperty("status").GetInt32());
            using var body = JsonDocument.Parse(text.RootElement.GetProperty("body").GetString()!);
            Assert.Equal(credential.User.Id, body.RootElement.GetProperty("userId").GetGuid());
            Assert.NotEqual(bed.AuthorId, body.RootElement.GetProperty("userId").GetGuid());
            Assert.Equal(credential.User.Id.ToString(), body.RootElement.GetProperty("serviceId").GetString());
            Assert.Equal("en-US", body.RootElement.GetProperty("locale").GetString());
            Assert.Equal("2", body.RootElement.GetProperty("query").GetString());
            Assert.Equal("", body.RootElement.GetProperty("authorization").GetString());
            Assert.Equal(1, executed);
        }

        await using (var context = bed.Write())
        {
            await new AccessCommands(context).SetUserAccess(credential.User.Id, [BuiltInAccessPersistence.Users.Id],
                new AccessSelection(["News.Write"], ["News.Write"]), default);
        }
        using (var restricted = await client.PostAsJsonAsync("/mcp", message))
        {
            using var json = JsonDocument.Parse(await restricted.Content.ReadAsStringAsync());
            Assert.True(json.RootElement.GetProperty("result").GetProperty("isError").GetBoolean());
            Assert.Equal(1, executed);
        }
        using (var direct = await client.PostAsJsonAsync("/test/command", new { }))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, direct.StatusCode);
            Assert.Equal(1, executed);
        }

        client.DefaultRequestHeaders.Add("Origin", "https://unapproved.example");
        using (var origin = await client.PostAsJsonAsync("/mcp", message))
        {
            Assert.Equal(HttpStatusCode.Forbidden, origin.StatusCode);
            Assert.Equal(1, executed);
        }
        client.DefaultRequestHeaders.Remove("Origin");
        using (var oversized = await client.PostAsJsonAsync("/mcp", new
        {
            jsonrpc = "2.0", id = 2, method = "tools/call",
            @params = new { name = "api_request", arguments = new { method = "GET", path = "/test/large" } }
        }))
        {
            Assert.Equal(HttpStatusCode.OK, oversized.StatusCode);
            using var json = JsonDocument.Parse(await oversized.Content.ReadAsStringAsync());
            var result = json.RootElement.GetProperty("result");
            Assert.True(result.GetProperty("isError").GetBoolean());
            using var text = JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()!);
            Assert.Equal(502, text.RootElement.GetProperty("status").GetInt32());
        }
        await using (var context = bed.Write())
        {
            Assert.False((await new ServiceUserStore(context, TimeProvider.System)
                .Rotate(credential.User.Id, credential.User.Version, default)).IsNone());
        }
        using (var revoked = await client.PostAsJsonAsync("/mcp", message))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
            Assert.Equal(1, executed);
        }
        using (var trailingSlash = await client.PostAsJsonAsync("/MCP/", message))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, trailingSlash.StatusCode);
            Assert.Equal(1, executed);
        }
        await app.StopAsync();
    }

    [Fact]
    public async Task DisabledTransportDoesNotAuthenticateOrInvokeThePipeline()
    {
        var options = Substitute.For<IOptionsMonitor<McpConfiguration>>();
        options.CurrentValue.Returns(new McpConfiguration());
        var accounts = Substitute.For<IOptionsMonitor<AccountsConfiguration>>();
        accounts.CurrentValue.Returns(new AccountsConfiguration { ServiceUser = true });
        var store = Substitute.For<IServiceUserStore>();
        var middleware = new McpMiddleware(_ => throw new InvalidOperationException(), NullLogger<McpMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Request.Path = "/mcp";
        await middleware.InvokeAsync(context, store, options, accounts, TimeProvider.System);
        Assert.Equal(404, context.Response.StatusCode);
        await store.DidNotReceiveWithAnyArgs().Authenticate(default!, default);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Basic abc")]
    [InlineData("Bearer")]
    [InlineData("Bearer   ")]
    [InlineData("invalid header value")]
    public async Task InvalidAuthorizationHeadersAreRejectedBeforeAuthentication(string? authorization)
    {
        var options = Substitute.For<IOptionsMonitor<McpConfiguration>>();
        options.CurrentValue.Returns(new McpConfiguration { Enabled = true });
        var accounts = Substitute.For<IOptionsMonitor<AccountsConfiguration>>();
        accounts.CurrentValue.Returns(new AccountsConfiguration { ServiceUser = true });
        var store = Substitute.For<IServiceUserStore>();
        var middleware = new McpMiddleware(_ => throw new InvalidOperationException(), NullLogger<McpMiddleware>.Instance);
        var context = new DefaultHttpContext();
        context.Request.Path = "/mcp";
        context.Request.Headers.Authorization = authorization;

        await middleware.InvokeAsync(context, store, options, accounts, TimeProvider.System);

        Assert.Equal(401, context.Response.StatusCode);
        Assert.Equal("Bearer", context.Response.Headers.WWWAuthenticate);
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        await store.DidNotReceiveWithAnyArgs().Authenticate(default!, default);
    }

    [Fact]
    public async Task MultipleOriginsAreRejectedAndAnAllowedOriginStillRequiresValidCredentials()
    {
        var options = Substitute.For<IOptionsMonitor<McpConfiguration>>();
        options.CurrentValue.Returns(new McpConfiguration
        {
            Enabled = true,
            AllowedOrigins = ["https://approved.example"]
        });
        var accounts = Substitute.For<IOptionsMonitor<AccountsConfiguration>>();
        accounts.CurrentValue.Returns(new AccountsConfiguration { ServiceUser = true });
        var store = Substitute.For<IServiceUserStore>();
        store.Authenticate("invalid", Arg.Any<CancellationToken>()).Returns(None);
        var middleware = new McpMiddleware(_ => throw new InvalidOperationException(), NullLogger<McpMiddleware>.Instance);
        using var cancellation = new CancellationTokenSource();
        var rejected = new DefaultHttpContext();
        rejected.Request.Path = "/mcp";
        rejected.Request.Headers.Origin = new[] { "https://approved.example", "https://approved.example" };
        rejected.Request.Headers.Authorization = "Bearer invalid";

        await middleware.InvokeAsync(rejected, store, options, accounts, TimeProvider.System);

        Assert.Equal(403, rejected.Response.StatusCode);
        await store.DidNotReceiveWithAnyArgs().Authenticate(default!, default);
        var allowed = new DefaultHttpContext { RequestAborted = cancellation.Token };
        allowed.Request.Path = "/mcp";
        allowed.Request.Headers.Origin = "https://approved.example";
        allowed.Request.Headers.Authorization = "Bearer invalid";

        await middleware.InvokeAsync(allowed, store, options, accounts, TimeProvider.System);

        Assert.Equal(401, allowed.Response.StatusCode);
        Assert.Equal("Bearer error=\"invalid_token\"", allowed.Response.Headers.WWWAuthenticate);
        await store.Received(1).Authenticate("invalid", cancellation.Token);
    }

    [Fact]
    public async Task DisabledServiceUsersBlockMcpButDoNotBlockOtherPaths()
    {
        var options = Substitute.For<IOptionsMonitor<McpConfiguration>>();
        options.CurrentValue.Returns(new McpConfiguration { Enabled = true });
        var accounts = Substitute.For<IOptionsMonitor<AccountsConfiguration>>();
        accounts.CurrentValue.Returns(new AccountsConfiguration { ServiceUser = false });
        var store = Substitute.For<IServiceUserStore>();
        var calls = 0;
        var middleware = new McpMiddleware(_ =>
        {
            calls++;
            return Task.CompletedTask;
        }, NullLogger<McpMiddleware>.Instance);
        var mcp = new DefaultHttpContext();
        mcp.Request.Path = "/mcp";
        await middleware.InvokeAsync(mcp, store, options, accounts, TimeProvider.System);
        var other = new DefaultHttpContext();
        other.Request.Path = "/other";
        await middleware.InvokeAsync(other, store, options, accounts, TimeProvider.System);

        Assert.Equal(404, mcp.Response.StatusCode);
        Assert.Equal(1, calls);
        await store.DidNotReceiveWithAnyArgs().Authenticate(default!, default);
    }
}
