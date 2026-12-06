using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Behind.Common;
using Behind.Operator.Common;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Http;

public sealed class OperatorHttpExecutor : IOperatorNodeExecutor, IOperatorNodeExecutorAvailability
{
    private static readonly ImmutableHashSet<string> ResponseHeaders =
        ImmutableHashSet.Create(StringComparer.OrdinalIgnoreCase, "content-type", "content-length",
            "cache-control", "etag", "last-modified", "date");
    private static readonly ImmutableHashSet<string> Methods =
        ImmutableHashSet.Create(StringComparer.Ordinal, "GET", "HEAD", "POST", "PUT", "PATCH", "DELETE");
    private readonly IOptionsMonitor<OperatorHttpConfiguration> _configuration;
    private readonly Func<OperatorHttpConfiguration, HttpMessageHandler> _handlerFactory;
    private readonly Option<IOperatorSecretStore> _secretStore;

    public OperatorHttpExecutor(IOptionsMonitor<OperatorHttpConfiguration> configuration)
        : this(configuration, CreateHandler)
    {
    }

    public OperatorHttpExecutor(IOptionsMonitor<OperatorHttpConfiguration> configuration,
        IOperatorSecretStore secretStore)
        : this(configuration, CreateHandler, Some(secretStore))
    {
    }

    internal OperatorHttpExecutor(
        IOptionsMonitor<OperatorHttpConfiguration> configuration,
        Func<OperatorHttpConfiguration, HttpMessageHandler> handlerFactory,
        Option<IOperatorSecretStore> secretStore = default)
    {
        _configuration = configuration;
        _handlerFactory = handlerFactory;
        _secretStore = secretStore;
    }

    public OperatorCapability Capability { get; } = new(
        new OperatorCapabilityReference("operator.http.request", new Version(1, 1, 0)),
        "operator.http.request",
        OperatorNodeKind.Integration,
        OperatorStage.Execution,
        [
            new OperatorPort("url", OperatorDataType.Text, true),
            new OperatorPort("method", OperatorDataType.Text, true),
            new OperatorPort("body", OperatorDataType.Text, false),
            new OperatorPort("contentType", OperatorDataType.Text, false),
            new OperatorPort("requestHeaders", OperatorDataType.Object, false),
            new OperatorPort("authorization", OperatorDataType.Secret, false)
        ],
        [
            new OperatorPort("status", OperatorDataType.Number, true),
            new OperatorPort("headers", OperatorDataType.Object, true),
            new OperatorPort("body", OperatorDataType.Text, true)
        ],
        ImmutableHashSet.Create(OperatorHost.Web, OperatorHost.Console),
        ["Operator.Write"],
        true,
        OperatorRetrySafety.Never);

    public bool IsAvailable
    {
        get
        {
            try
            {
                var settings = _configuration.CurrentValue;
                return ValidConfiguration(settings);
            }
            catch
            {
                return false;
            }
        }
    }

    public async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        OperatorHttpConfiguration settings;
        try
        {
            settings = _configuration.CurrentValue;
        }
        catch
        {
            throw Failure("operator.http.configuration.invalid", "HTTP configuration is invalid.");
        }
        if (!ValidConfiguration(settings))
        {
            throw Failure("operator.http.configuration.invalid", "HTTP configuration is invalid.");
        }

        if (execution.Inputs.Keys.Any(key => key is not ("url" or "method" or "body" or "contentType" or "requestHeaders" or "authorization"))
            || !execution.Inputs.TryGetValue("url", out var urlValue) || urlValue is not OperatorText url
            || !execution.Inputs.TryGetValue("method", out var methodValue) || methodValue is not OperatorText method
            || !Methods.Contains(method.Value)
            || !Uri.TryCreate(url.Value, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.IsNullOrEmpty(uri.Fragment)
            || uri.HostNameType is UriHostNameType.Unknown
            || execution.Inputs.TryGetValue("body", out var bodyValue)
                && (bodyValue is not OperatorText bodyText || bodyText.Value is null)
            || execution.Inputs.TryGetValue("contentType", out var contentTypeValue)
                && (contentTypeValue is not OperatorText contentType || !execution.Inputs.ContainsKey("body")
                    || contentType.Value is null || Encoding.UTF8.GetByteCount(contentType.Value) > settings.MaximumRequestHeaderValueBytes
                    || contentType.Value.Any(character => character < ' ' || character > '~')
                    || !MediaTypeHeaderValue.TryParse(contentType.Value, out _))
            || execution.Inputs.ContainsKey("body") && method.Value is "GET" or "HEAD")
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.http.input.invalid"));
        }

        var body = execution.Inputs.TryGetValue("body", out var value) ? ((OperatorText)value).Value : "";
        if (Encoding.UTF8.GetByteCount(body) > settings.MaximumRequestBytes)
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.http.request.too-large"));
        }

        var requestHeaders = execution.Inputs.TryGetValue("requestHeaders", out var headerInput)
            ? headerInput as OperatorObject
            : new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty);
        if (requestHeaders is null || !ValidHeaders(requestHeaders, settings)
            || requestHeaders.Values.Count + (execution.Inputs.ContainsKey("contentType") ? 1 : 0)
                + (execution.Inputs.ContainsKey("authorization") ? 1 : 0) > settings.MaximumRequestHeaders
            || execution.Inputs.TryGetValue("authorization", out var authorization)
                && (authorization is not OperatorSecretReference || uri.Scheme != "https"))
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.http.headers.denied"));
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(settings.TimeoutMilliseconds);
        using var client = new HttpClient(_handlerFactory(settings)) { Timeout = Timeout.InfiniteTimeSpan };
        using var request = new HttpRequestMessage(new HttpMethod(method.Value), uri);
        foreach (var header in requestHeaders.Values)
        {
            request.Headers.TryAddWithoutValidation(header.Key, ((OperatorText)header.Value).Value);
        }
        if (execution.Inputs.ContainsKey("body"))
        {
            request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(body));
            if (execution.Inputs.TryGetValue("contentType", out var mediaType))
            {
                request.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(((OperatorText)mediaType).Value);
            }
        }

        try
        {
            var secretText = "";
            if (execution.Inputs.TryGetValue("authorization", out var secretInput))
            {
                secretText = await ResolveAuthorizationAsync((OperatorSecretReference)secretInput, execution.Context, settings, timeout.Token);
                request.Headers.Authorization = AuthenticationHeaderValue.Parse(secretText);
            }
            var headerBytes = request.Headers.Concat(request.Content is null
                    ? Enumerable.Empty<KeyValuePair<string, IEnumerable<string>>>()
                    : request.Content.Headers)
                .Sum(header => (long)Encoding.UTF8.GetByteCount(header.Key)
                    + header.Value.Sum(item => (long)Encoding.UTF8.GetByteCount(item)) + 4);
            if (headerBytes > settings.MaximumRequestHeaderBytes)
            {
                throw Failure("operator.http.headers.too-large", "HTTP request headers exceed the configured limit.");
            }
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (response.Content.Headers.ContentLength > settings.MaximumResponseBytes)
            {
                throw Failure("operator.http.response.too-large", "HTTP response exceeds the configured limit.");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[Math.Min(settings.MaximumResponseBytes, 8192)];
            while (true)
            {
                var read = await stream.ReadAsync(chunk, timeout.Token);
                if (read == 0)
                {
                    break;
                }
                if (buffer.Length + read > settings.MaximumResponseBytes)
                {
                    throw Failure("operator.http.response.too-large", "HTTP response exceeds the configured limit.");
                }
                buffer.Write(chunk, 0, read);
            }

            var headers = response.Headers.Concat(response.Content.Headers)
                .Where(header => ResponseHeaders.Contains(header.Key))
                .GroupBy(header => header.Key.ToLowerInvariant(), StringComparer.Ordinal)
                .ToImmutableDictionary(group => group.Key,
                    group => (OperatorValue)new OperatorTextList(group.SelectMany(header => header.Value).ToImmutableArray()),
                    StringComparer.Ordinal);
            var responseBytes = buffer.ToArray();
            if (secretText.Length > 0 && (responseBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(secretText)) >= 0
                || responseBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(request.Headers.Authorization!.Parameter!)) >= 0
                || headers.Values.Cast<OperatorTextList>().Any(header => header.Values.Any(item =>
                    item.Contains(secretText, StringComparison.Ordinal)
                    || item.Contains(request.Headers.Authorization!.Parameter!, StringComparison.Ordinal)))))
            {
                throw Failure("operator.http.response.sensitive", "HTTP response contains authorization material.");
            }
            return ImmutableDictionary<string, OperatorValue>.Empty
                .Add("status", new OperatorNumber((int)response.StatusCode))
                .Add("headers", new OperatorObject(headers))
                .Add("body", new OperatorText(ResponseEncoding(response.Content.Headers.ContentType).GetString(responseBytes)));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw Failure("operator.http.timeout", "HTTP request timed out.");
        }
        catch (HttpRequestException)
        {
            throw Failure("operator.http.request.failed", "HTTP request failed.");
        }
        catch (IOException)
        {
            throw Failure("operator.http.request.failed", "HTTP request failed.");
        }
    }

    private static Encoding ResponseEncoding(MediaTypeHeaderValue? contentType)
    {
        try
        {
            return string.IsNullOrWhiteSpace(contentType?.CharSet)
                ? Encoding.UTF8
                : Encoding.GetEncoding(contentType.CharSet.Trim('"'));
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8;
        }
    }

    private async Task<string> ResolveAuthorizationAsync(OperatorSecretReference reference, OperatorRunContext context,
        OperatorHttpConfiguration settings, CancellationToken cancellationToken)
    {
        try
        {
            var resolver = _secretStore.Match(() => throw new InvalidOperationException(), value => value);
            var secret = (await resolver.ReadAsync(reference, context, cancellationToken))
                .Match(() => throw new InvalidOperationException(), value => value);
            if (secret.Length == 0 || secret.Length > settings.MaximumAuthorizationBytes)
            {
                throw new InvalidOperationException();
            }
            var text = new UTF8Encoding(false, true).GetString(secret.Span);
            if (text.Any(character => character < ' ' || character > '~')
                || !AuthenticationHeaderValue.TryParse(text, out var parsed)
                || string.IsNullOrEmpty(parsed.Parameter))
            {
                throw new InvalidOperationException();
            }
            return text;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            throw Failure("operator.http.authorization.failed", "HTTP authorization could not be resolved.");
        }
    }

    private static bool SafeHeaderName(string name) =>
        !string.IsNullOrEmpty(name) && name.All(character => char.IsAsciiLetterOrDigit(character) || character == '-')
        && !name.StartsWith("content-", StringComparison.OrdinalIgnoreCase)
        && !new[] { "authorization", "proxy-authorization", "proxy-connection", "host", "cookie", "cookie2",
            "connection", "transfer-encoding", "te", "trailer", "upgrade", "expect", "keep-alive" }
            .Contains(name, StringComparer.OrdinalIgnoreCase);

    private static bool ValidHeaders(OperatorObject headers, OperatorHttpConfiguration settings)
    {
        if (headers.Values.Count > settings.MaximumRequestHeaders
            || headers.Values.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != headers.Values.Count)
        {
            return false;
        }
        long bytes = 0;
        foreach (var header in headers.Values)
        {
            if (!SafeHeaderName(header.Key)
                || header.Value is not OperatorText text || text.Value is null
                || text.Value.Any(character => character < ' ' || character > '~')
                || Encoding.UTF8.GetByteCount(text.Value) > settings.MaximumRequestHeaderValueBytes)
            {
                return false;
            }
            bytes += Encoding.UTF8.GetByteCount(header.Key) + Encoding.UTF8.GetByteCount(text.Value) + 4;
        }
        return bytes <= settings.MaximumRequestHeaderBytes;
    }

    private static bool ValidConfiguration(OperatorHttpConfiguration settings) =>
        settings is not null && settings.TimeoutMilliseconds > 0
        && settings.MaximumResponseBytes > 0 && settings.MaximumRequestBytes > 0
        && settings.MaximumResponseHeadersKilobytes > 0
        && settings.MaximumRequestHeaders > 0 && settings.MaximumRequestHeaderBytes > 0
        && settings.MaximumRequestHeaderValueBytes > 0 && settings.MaximumAuthorizationBytes > 0;

    internal static HttpMessageHandler CreateHandler(OperatorHttpConfiguration settings) =>
        new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            Credentials = null,
            AutomaticDecompression = DecompressionMethods.None,
            MaxResponseHeadersLength = settings.MaximumResponseHeadersKilobytes
        };

    private static OperatorExecutionException Failure(string code, string reason) => new(code, reason);
}
