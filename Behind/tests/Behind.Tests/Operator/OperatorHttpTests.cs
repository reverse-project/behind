using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using Behind.Common;
using Behind.Operator.Common;
using Behind.Operator.Domain;
using Behind.Operator.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorHttpTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GraphExecutesHttpWithFixtureAndParameterBindingsOnlyWhenAuthorized(bool permitted)
    {
        var handler = new FakeHandler(async (request, token) =>
        {
            Assert.Equal("{\"name\":\"example\"}", await request.Content!.ReadAsStringAsync(token));
            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new StringContent("{\"id\":\"created\"}", Encoding.UTF8, "application/json")
            };
        });
        var executor = Executor(handler);
        var fixture = new OperatorFixture(Guid.NewGuid(), "request payload", new OperatorText("{\"name\":\"example\"}"));
        var node = new OperatorNode(Guid.NewGuid(), "Create approved resource", executor.Capability.Reference,
            ImmutableDictionary<string, OperatorInput>.Empty
                .Add("url", new OperatorGraphInput("endpoint"))
                .Add("method", new OperatorLiteralInput(new OperatorText("POST")))
                .Add("body", new OperatorFixtureInput(fixture.Id))
                .Add("contentType", new OperatorLiteralInput(new OperatorText("application/json"))), None);
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Create resource", [node],
            [], [fixture], [], OperatorErrorPolicy.Stop, None)
        {
            Inputs = [new OperatorPort("endpoint", OperatorDataType.Text, true)],
            Outputs =
            [
                new OperatorGraphOutput("httpStatus", OperatorDataType.Number, new OperatorOutputInput(node.Id, "status")),
                new OperatorGraphOutput("response", OperatorDataType.Text, new OperatorOutputInput(node.Id, "body"))
            ]
        };
        var engine = new OperatorExecutionEngine([executor], new Authorization(permitted),
            NullLogger<OperatorExecutionEngine>.Instance);
        var validation = await engine.ExecuteAsync(new VersionedKey<Guid>(Guid.NewGuid()), graph, [],
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "http-graph-test", DateTimeOffset.UtcNow),
            ImmutableDictionary<string, OperatorValue>.Empty.Add("endpoint", new OperatorText("https://example.test/resources")),
            OperatorHost.Console, default);
        var result = validation.Match(_ => throw new InvalidOperationException(), value => value);
        Assert.Equal(permitted ? OperatorRunStatus.Succeeded : OperatorRunStatus.Failed, result.Run.Status);
        Assert.Equal(permitted ? 1 : 0, handler.Calls);
        if (permitted)
        {
            Assert.Equal(new OperatorNumber(201), result.Root.Outputs["httpStatus"]);
            Assert.Equal(new OperatorText("{\"id\":\"created\"}"), result.Root.Outputs["response"]);
        }
        else
        {
            Assert.Empty(result.Root.Outputs);
        }
    }

    [Fact]
    public async Task SendsApprovedRequestAndReturnsBoundedResponseWithoutSensitiveHeaders()
    {
        var handler = new FakeHandler(async (request, token) =>
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal("https://example.test/items?q=1", request.RequestUri!.AbsoluteUri);
            Assert.Equal("payload", await request.Content!.ReadAsStringAsync(token));
            Assert.Equal("application/json", request.Content.Headers.ContentType!.ToString());
            Assert.Null(request.Headers.Authorization);
            var response = new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = new ByteArrayContent(Encoding.Latin1.GetBytes("héllo"))
            };
            response.Headers.TryAddWithoutValidation("Set-Cookie", "session=secret");
            response.Headers.TryAddWithoutValidation("X-Api-Key", "secret");
            response.Content.Headers.ContentType = new MediaTypeHeaderValue("text/plain") { CharSet = "iso-8859-1" };
            return response;
        });
        var executor = Executor(handler);
        var execution = Execution(executor, "https://example.test/items?q=1", "POST", "payload");
        execution = execution with { Inputs = execution.Inputs.Add("contentType", new OperatorText("application/json")) };
        var result = await executor.ExecuteAsync(execution, default);
        var output = result.Match(_ => throw new InvalidOperationException(), value => value);

        Assert.Equal(new OperatorNumber(201), output["status"]);
        Assert.Equal(new OperatorText("héllo"), output["body"]);
        var headers = ((OperatorObject)output["headers"]).Values;
        Assert.Equal("text/plain; charset=iso-8859-1", Assert.Single(((OperatorTextList)headers["content-type"]).Values));
        Assert.DoesNotContain("set-cookie", headers.Keys);
        Assert.DoesNotContain("x-api-key", headers.Keys);
        Assert.Equal(1, handler.Calls);
        Assert.Equal(OperatorNodeKind.Integration, executor.Capability.Kind);
        Assert.True(executor.Capability.HasSideEffects);
        Assert.Equal(OperatorRetrySafety.Never, executor.Capability.RetrySafety);
        Assert.Contains("Operator.Write", executor.Capability.RequiredPermissions);
    }

    [Theory]
    [InlineData("https://user:password@example.test/", "POST")]
    [InlineData("https://example.test/#fragment", "POST")]
    [InlineData("file:///etc/passwd", "GET")]
    [InlineData("https://example.test/", "post")]
    public async Task RejectsInvalidRequestsBeforeHandlerCreation(string url, string method)
    {
        var created = false;
        var executor = new OperatorHttpExecutor(new Monitor(Settings()), _ =>
        {
            created = true;
            throw new InvalidOperationException();
        });
        var result = await executor.ExecuteAsync(Execution(executor, url, method), default);
        Assert.False(result.IsValid);
        Assert.False(created);
    }

    [Fact]
    public async Task RejectsInvalidCredentialInputs()
    {
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException());
        var executor = Executor(handler, new OperatorHttpConfiguration());
        var execution = Execution(executor, "https://example.test/", "POST");
        execution = execution with { Inputs = execution.Inputs.Add("authorization", new OperatorText("secret")) };
        Assert.False((await executor.ExecuteAsync(execution, default)).IsValid);
        execution = Execution(executor, "https://example.test/", "POST", "data");
        execution = execution with { Inputs = execution.Inputs.Add("contentType", new OperatorText("text/plain\r\nAuthorization: secret")) };
        Assert.False((await executor.ExecuteAsync(execution, default)).IsValid);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public void RegistrationAddsOnlyOneOperatorIntegrationExecutor()
    {
        using var provider = new ServiceCollection().AddOperatorHttpExecutor().BuildServiceProvider();
        var executor = Assert.Single(provider.GetServices<IOperatorNodeExecutor>());
        Assert.Equal("operator.http.request", executor.Capability.Reference.Key);
        Assert.True(Assert.IsType<OperatorHttpExecutor>(executor).IsAvailable);
    }

    [Fact]
    public async Task AvailabilityTracksValidatedConfigurationReloadsAndExecutionFailsClosed()
    {
        var monitor = new Monitor(new OperatorHttpConfiguration());
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException());
        var executor = new OperatorHttpExecutor(monitor, _ => handler);
        Assert.True(executor.IsAvailable);
        monitor.Value = Settings();
        Assert.True(executor.IsAvailable);
        monitor.Value = Settings() with { MaximumRequestHeaderBytes = 0 };
        Assert.False(executor.IsAvailable);
        await Assert.ThrowsAsync<OperatorExecutionException>(async () =>
            await executor.ExecuteAsync(Execution(executor, "https://example.test/", "POST"), default));
        monitor.Value = new OperatorHttpConfiguration();
        Assert.True(executor.IsAvailable);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task OptionsBindingFailureIsUnavailableAndSanitized()
    {
        var executor = new OperatorHttpExecutor(new ThrowingMonitor());
        Assert.False(executor.IsAvailable);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(async () =>
            await executor.ExecuteAsync(Execution(executor, "https://example.test/", "POST"), default));
        Assert.Equal("operator.http.configuration.invalid", error.Code);
        Assert.DoesNotContain("private-token", error.ToString());
    }

    [Fact]
    public async Task RejectsRequestAndStreamingResponseOverLimits()
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new NonSeekableStream([1, 2, 3, 4, 5]))
        }));
        var executor = Executor(handler, Settings() with { MaximumRequestBytes = 2, MaximumResponseBytes = 4 });
        Assert.False((await executor.ExecuteAsync(Execution(executor, "https://example.test/", "POST", "€"), default)).IsValid);
        Assert.Equal(0, handler.Calls);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(async () =>
            await executor.ExecuteAsync(Execution(executor, "https://example.test/", "POST"), default));
        Assert.Equal("operator.http.response.too-large", error.Code);
    }

    [Fact]
    public async Task DoesNotFollowRedirectsAndOmitsLocation()
    {
        var handler = new FakeHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Redirect);
            response.Headers.Location = new Uri("https://unapproved.test/");
            return Task.FromResult(response);
        });
        var executor = Executor(handler);
        var result = await executor.ExecuteAsync(Execution(executor, "https://example.test/", "POST"), default);
        var output = result.Match(_ => throw new InvalidOperationException(), value => value);
        Assert.Equal(new OperatorNumber(302), output["status"]);
        Assert.DoesNotContain("location", ((OperatorObject)output["headers"]).Values.Keys);
        Assert.Equal(1, handler.Calls);
        using var production = (SocketsHttpHandler)OperatorHttpExecutor.CreateHandler(Settings());
        Assert.False(production.AllowAutoRedirect);
        Assert.False(production.UseProxy);
        Assert.False(production.UseCookies);
        Assert.Null(production.Credentials);
        Assert.Equal(DecompressionMethods.None, production.AutomaticDecompression);
    }

    [Theory]
    [InlineData("https://other.test/", "GET")]
    [InlineData("https://example.test:444/", "POST")]
    [InlineData("http://example.test/", "DELETE")]
    public async Task ArbitraryDestinationsNeedNoConfiguration(string url, string method)
    {
        var handler = new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        var executor = Executor(handler, new OperatorHttpConfiguration());
        Assert.True((await executor.ExecuteAsync(Execution(executor, url, method), default)).IsValid);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task ProductionTransportSendsToLoopbackWithoutDestinationConfiguration()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var origin = $"http://127.0.0.1:{port}";
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var server = RespondAsync(listener, timeout.Token);
            var executor = new OperatorHttpExecutor(new Monitor(new OperatorHttpConfiguration()));
            var result = await executor.ExecuteAsync(Execution(executor, origin + "/resource", "POST"), timeout.Token);
            var request = await server;
            var output = result.Match(_ => throw new InvalidOperationException(), value => value);
            Assert.StartsWith("POST /resource HTTP/1.1", request);
            Assert.Equal(new OperatorNumber(202), output["status"]);
            Assert.Equal(new OperatorText("hello"), output["body"]);
        }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task<string> RespondAsync(TcpListener listener, CancellationToken cancellationToken)
    {
        using var connection = await listener.AcceptTcpClientAsync(cancellationToken);
        await using var stream = connection.GetStream();
        using var reader = new StreamReader(stream, Encoding.ASCII, leaveOpen: true);
        var firstLine = await reader.ReadLineAsync(cancellationToken) ?? "";
        while (!string.IsNullOrEmpty(await reader.ReadLineAsync(cancellationToken)))
        {
        }
        await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 202 Accepted\r\nContent-Length: 5\r\nConnection: close\r\n\r\nhello"), cancellationToken);
        return firstLine;
    }

    [Fact]
    public async Task CallerCancellationPropagatesAndTimeoutIsSanitized()
    {
        var executor = Executor(new FakeHandler(async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException();
        }), Settings() with { TimeoutMilliseconds = 10 });
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(async () =>
            await executor.ExecuteAsync(Execution(executor, "https://example.test/", "POST"), default));
        Assert.Equal("operator.http.timeout", error.Code);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await executor.ExecuteAsync(Execution(executor, "https://example.test/", "POST"), cancelled.Token));
    }

    [Fact]
    public async Task TransportExceptionsDoNotExposeUrlsOrCredentials()
    {
        var executor = Executor(new FakeHandler((_, _) =>
            throw new HttpRequestException("https://example.test/?credential=secret")));
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(async () =>
            await executor.ExecuteAsync(Execution(executor, "https://example.test/", "POST"), default));
        Assert.Equal("operator.http.request.failed", error.Code);
        Assert.DoesNotContain("secret", error.ToString());
    }

    [Fact]
    public async Task SendsAllowedBoundedHeadersAndAuthorizedSecretWithoutReturningIt()
    {
        var reference = new OperatorSecretReference("vault", "api-token");
        var context = new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "secret-test", DateTimeOffset.UtcNow);
        var resolver = new SecretResolver((received, receivedContext, token) =>
        {
            Assert.Equal(reference, received);
            Assert.Equal(context, receivedContext);
            token.ThrowIfCancellationRequested();
            return new(Some<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes("Bearer private-token")));
        });
        var handler = new FakeHandler((request, _) =>
        {
            Assert.Equal("private-token", request.Headers.Authorization!.Parameter);
            Assert.Equal("value", Assert.Single(request.Headers.GetValues("X-Request-Tag")));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("safe") });
        });
        var settings = AuthSettings();
        var executor = new OperatorHttpExecutor(new Monitor(settings), _ => handler, Some<IOperatorSecretStore>(resolver));
        var execution = AuthExecution(executor) with { Context = context };
        var result = await executor.ExecuteAsync(execution, default);
        var output = result.Match(_ => throw new InvalidOperationException(), value => value);
        Assert.Equal(new OperatorText("safe"), output["body"]);
        Assert.DoesNotContain("private-token", output.ToString());
        Assert.Equal(1, resolver.Calls);
    }

    [Fact]
    public async Task AuthorizationAndContentTypeParticipateInHeaderBudgets()
    {
        var resolver = new SecretResolver((_, _, _) => new(Some<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes("Bearer private-token"))));
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException());
        var executor = new OperatorHttpExecutor(new Monitor(AuthSettings() with { MaximumRequestHeaderBytes = 35 }),
            _ => handler, Some<IOperatorSecretStore>(resolver));
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(async () =>
            await executor.ExecuteAsync(AuthExecution(executor), default));
        Assert.Equal("operator.http.headers.too-large", error.Code);
        Assert.Equal(0, handler.Calls);
        executor = new OperatorHttpExecutor(new Monitor(AuthSettings() with { MaximumRequestHeaderValueBytes = 3 }),
            _ => handler);
        var execution = Execution(executor, "https://example.test/", "POST", "body");
        execution = execution with { Inputs = execution.Inputs.Add("contentType", new OperatorText("application/json")) };
        Assert.False((await executor.ExecuteAsync(execution, default)).IsValid);
    }

    [Theory]
    [InlineData("Host", "evil.test")]
    [InlineData("Authorization", "Bearer private-token")]
    [InlineData("Cookie", "session=token")]
    [InlineData("Content-Length", "100")]
    [InlineData("Connection", "keep-alive")]
    [InlineData("X-Request-Tag", "value\r\nAuthorization: injected")]
    public async Task RejectsReservedOrInjectedHeadersBeforeResolvingSecrets(string name, string value)
    {
        var resolver = new SecretResolver((_, _, _) => throw new InvalidOperationException("secret"));
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException());
        var executor = new OperatorHttpExecutor(new Monitor(AuthSettings()), _ => handler, Some<IOperatorSecretStore>(resolver));
        var execution = AuthExecution(executor);
        execution = execution with
        {
            Inputs = execution.Inputs.SetItem("requestHeaders", new OperatorObject(
                ImmutableDictionary<string, OperatorValue>.Empty.Add(name, new OperatorText(value))))
        };
        Assert.False((await executor.ExecuteAsync(execution, default)).IsValid);
        Assert.Equal(0, resolver.Calls);
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData(1, 100, 100)]
    [InlineData(32, 1, 100)]
    [InlineData(32, 100, 1)]
    public async Task EnforcesHeaderCountTotalAndIndividualBounds(int count, int total, int individual)
    {
        var settings = AuthSettings() with
        {
            MaximumRequestHeaders = count, MaximumRequestHeaderBytes = total, MaximumRequestHeaderValueBytes = individual
        };
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException());
        var executor = new OperatorHttpExecutor(new Monitor(settings), _ => handler);
        var execution = Execution(executor, "https://example.test/", "POST");
        execution = execution with
        {
            Inputs = execution.Inputs.Add("requestHeaders", new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("X-Request-Tag", new OperatorText("value")).Add("Accept", new OperatorText("application/json"))))
        };
        Assert.False((await executor.ExecuteAsync(execution, default)).IsValid);
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData("Bearer token\r\nX-Injected: yes")]
    [InlineData("Bearer")]
    [InlineData("Bearer privé")]
    [InlineData("Bearer excessively-long-token")]
    public async Task InvalidOrOversizedSecretFailsWithoutExposure(string secret)
    {
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException());
        var resolver = new SecretResolver((_, _, _) => new(Some<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes(secret))));
        var executor = new OperatorHttpExecutor(new Monitor(AuthSettings() with { MaximumAuthorizationBytes = 16 }),
            _ => handler, Some<IOperatorSecretStore>(resolver));
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(async () =>
            await executor.ExecuteAsync(AuthExecution(executor), default));
        Assert.Equal("operator.http.authorization.failed", error.Code);
        Assert.DoesNotContain(secret, error.ToString());
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task MissingOrFailingSecretResolverIsSanitized()
    {
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException());
        var executor = new OperatorHttpExecutor(new Monitor(AuthSettings()), _ => handler);
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(async () =>
            await executor.ExecuteAsync(AuthExecution(executor), default));
        Assert.Equal("operator.http.authorization.failed", error.Code);
        var resolver = new SecretResolver((_, _, _) => throw new Exception("private-token vault detail"));
        executor = new OperatorHttpExecutor(new Monitor(AuthSettings()), _ => handler, Some<IOperatorSecretStore>(resolver));
        error = await Assert.ThrowsAsync<OperatorExecutionException>(async () =>
            await executor.ExecuteAsync(AuthExecution(executor), default));
        Assert.DoesNotContain("private-token", error.ToString());
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task SecretResolverDenialAndCancellationDoNotSendRequests()
    {
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException());
        var resolver = new SecretResolver((_, _, _) => new(None));
        var executor = new OperatorHttpExecutor(new Monitor(AuthSettings()), _ => handler, Some<IOperatorSecretStore>(resolver));
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(async () =>
            await executor.ExecuteAsync(AuthExecution(executor), default));
        Assert.Equal("operator.http.authorization.failed", error.Code);
        using var cancellation = new CancellationTokenSource();
        resolver = new SecretResolver((_, _, token) =>
        {
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            return new(None);
        });
        executor = new OperatorHttpExecutor(new Monitor(AuthSettings()), _ => handler, Some<IOperatorSecretStore>(resolver));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await executor.ExecuteAsync(AuthExecution(executor), cancellation.Token));
        Assert.Equal(0, handler.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RejectsDirectCredentialEchoInBodyOrPermittedResponseHeader(bool echoHeader)
    {
        var resolver = new SecretResolver((_, _, _) => new(Some<ReadOnlyMemory<byte>>(Encoding.UTF8.GetBytes("Bearer private-token"))));
        var handler = new FakeHandler((_, _) =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(echoHeader ? "safe" : "private-token")
            };
            if (echoHeader)
            {
                response.Headers.TryAddWithoutValidation("ETag", "private-token");
            }
            return Task.FromResult(response);
        });
        var executor = new OperatorHttpExecutor(new Monitor(AuthSettings()), _ => handler, Some<IOperatorSecretStore>(resolver));
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(async () =>
            await executor.ExecuteAsync(AuthExecution(executor), default));
        Assert.Equal("operator.http.response.sensitive", error.Code);
        Assert.DoesNotContain("private-token", error.ToString());
    }

    [Fact]
    public async Task SecretRequiresHttps()
    {
        var resolver = new SecretResolver((_, _, _) => throw new InvalidOperationException());
        var handler = new FakeHandler((_, _) => throw new InvalidOperationException());
        var executor = new OperatorHttpExecutor(new Monitor(AuthSettings()), _ => handler, Some<IOperatorSecretStore>(resolver));
        var execution = AuthExecution(executor);
        execution = execution with { Inputs = execution.Inputs.SetItem("url", new OperatorText("http://example.test/")) };
        Assert.False((await executor.ExecuteAsync(execution, default)).IsValid);
        Assert.Equal(0, handler.Calls);
        Assert.Equal(0, resolver.Calls);
    }

    private static OperatorHttpConfiguration AuthSettings() => Settings();

    private static OperatorNodeExecution AuthExecution(IOperatorNodeExecutor executor)
    {
        var execution = Execution(executor, "https://example.test/", "POST");
        return execution with
        {
            Inputs = execution.Inputs
                .Add("authorization", new OperatorSecretReference("vault", "api-token"))
                .Add("requestHeaders", new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                    .Add("X-Request-Tag", new OperatorText("value"))))
        };
    }

    [Fact]
    public async Task InvalidLimitsFailClosed()
    {
        var executor = Executor(new FakeHandler((_, _) => throw new InvalidOperationException()),
            Settings() with { MaximumResponseBytes = 0 });
        var error = await Assert.ThrowsAsync<OperatorExecutionException>(async () =>
            await executor.ExecuteAsync(Execution(executor, "https://example.test/", "POST"), default));
        Assert.Equal("operator.http.configuration.invalid", error.Code);
    }

    private static OperatorHttpConfiguration Settings() => new();

    private static OperatorHttpExecutor Executor(FakeHandler handler, OperatorHttpConfiguration? settings = null) =>
        new(new Monitor(settings ?? Settings()), _ => handler);

    private static OperatorNodeExecution Execution(IOperatorNodeExecutor executor, string url, string method, string? body = null)
    {
        var inputs = ImmutableDictionary<string, OperatorValue>.Empty
            .Add("url", new OperatorText(url)).Add("method", new OperatorText(method));
        if (body is not null)
        {
            inputs = inputs.Add("body", new OperatorText(body));
        }
        return new OperatorNodeExecution(new OperatorNodeAddress([], Guid.NewGuid()),
            new OperatorExecutionNode(Guid.NewGuid(), "http", executor.Capability.Reference),
            new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "test", DateTimeOffset.UtcNow),
            inputs, "key");
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return send(request, cancellationToken);
        }
    }

    private sealed class NonSeekableStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }
    }

    private sealed class Monitor(OperatorHttpConfiguration value) : IOptionsMonitor<OperatorHttpConfiguration>
    {
        public OperatorHttpConfiguration Value { get; set; } = value;
        public OperatorHttpConfiguration CurrentValue => Value;
        public OperatorHttpConfiguration Get(string? name) => Value;
        public IDisposable? OnChange(Action<OperatorHttpConfiguration, string?> listener) => null;
    }

    private sealed class ThrowingMonitor : IOptionsMonitor<OperatorHttpConfiguration>
    {
        public OperatorHttpConfiguration CurrentValue => throw new InvalidOperationException("private-token");
        public OperatorHttpConfiguration Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<OperatorHttpConfiguration, string?> listener) => null;
    }

    private sealed class Authorization(bool permitted) : IOperatorExecutionAuthorization
    {
        public ValueTask<Validation<ValueTuple>> ValidateAsync(
            OperatorCapability capability, OperatorRunContext context, CancellationToken cancellationToken)
        {
            Assert.Contains("Operator.Write", capability.RequiredPermissions);
            return new(permitted ? Valid(new ValueTuple()) : Invalid<ValueTuple>(Error("operator.http.test.denied")));
        }
    }

    private sealed class SecretResolver(
            Func<OperatorSecretReference, OperatorRunContext, CancellationToken, ValueTask<Option<ReadOnlyMemory<byte>>>> resolve)
            : IOperatorSecretStore
        {
            public int Calls { get; private set; }
            public ValueTask<Option<ReadOnlyMemory<byte>>> ReadAsync(
                OperatorSecretReference reference, OperatorRunContext context, CancellationToken cancellationToken)
            {
                Calls++;
                return resolve(reference, context, cancellationToken);
            }
    }
}
