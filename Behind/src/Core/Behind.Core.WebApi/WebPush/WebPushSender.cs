using System.Net;
using System.Net.Sockets;
using Behind.Common;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Behind.Core.Common.Configuration;
using Behind.Core.Domain;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.WebPush;

public sealed class WebPushSender
{
    private static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        ConnectCallback = Connect
    }) { Timeout = Timeout.InfiniteTimeSpan };

    private readonly HttpClient _client;

    public WebPushSender() : this(Client)
    {
    }

    public WebPushSender(HttpClient client)
    {
        _client = client;
    }

    public async Task Send(WebPushSubscription subscription, WebPushConfiguration settings, CancellationToken cancellationToken)
    {
        if (!WebPushValidation.Endpoint(subscription.Endpoint, settings, out _)
            || !WebPushValidation.Keys(subscription.P256dh, subscription.Auth))
        {
            throw new InvalidOperationException("The push subscription is invalid.");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, settings.DeliveryTimeoutSeconds)));
        using var authentication = new VapidAuthentication(settings.PublicKey, settings.PrivateKey)
        {
            Subject = settings.Subject
        };
        var target = new PushSubscription
        {
            Endpoint = subscription.Endpoint,
            Keys = new Dictionary<string, string> { ["p256dh"] = subscription.P256dh, ["auth"] = subscription.Auth }
        };
        var client = new PushServiceClient(_client) { AutoRetryAfter = false };
        await client.RequestPushMessageDeliveryAsync(target,
            new PushMessage("{\"title\":\"Behind\",\"body\":\"You have a new notification\",\"link\":\"#/notifications\"}"),
            authentication, timeout.Token);
    }

    private static async ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
        if (addresses.Length == 0 || addresses.Any(address => !WebPushValidation.PublicAddress(address)))
        {
            throw new HttpRequestException("Push service resolved to a prohibited address.");
        }
        Option<Exception> last = None;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException exception)
            {
                last = exception;
                socket.Dispose();
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }
        throw new HttpRequestException(
            "Unable to connect to push service.",
            last.Match<Exception?>(() => null, exception => exception));
    }
}
