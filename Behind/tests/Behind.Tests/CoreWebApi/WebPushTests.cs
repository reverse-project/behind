using System.Net;
using System.Security.Cryptography;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Sqlite;
using Behind.Core.Domain;
using Behind.Core.WebApi.WebPush;
using Behind.Tests.Helpers;
using Lib.Net.Http.WebPush;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Behind.Tests.CoreWebApi;

public sealed class WebPushTests
{
    private static T Value<T>(Option<T> option) =>
        option.Match(() => throw new InvalidOperationException("Expected an option value."), value => value);

    [Fact]
    public void PrivateVapidKeyIsSensitiveInConfiguration()
    {
        Assert.True("Backend:Notifications:WebPush:PrivateKey".IsSensitiveConfigurationPath);
        Assert.True("backend:notifications:webpush:privatekey".IsSensitiveConfigurationPath);
        Assert.False("Backend:Notifications:WebPush:PublicKey".IsSensitiveConfigurationPath);
    }

    [Theory]
    [InlineData("http://fcm.googleapis.com/fcm/send/a")]
    [InlineData("https://fcm.googleapis.com.evil.example/a")]
    [InlineData("https://user@fcm.googleapis.com/a")]
    [InlineData("https://fcm.googleapis.com/a#fragment")]
    [InlineData("https://127.0.0.1/a")]
    [InlineData("https://fcm.googleapis.com:444/a")]
    public void InvalidEndpointsAreRejected(string endpoint)
    {
        Assert.False(WebPushValidation.Endpoint(endpoint, new WebPushConfiguration(), out _));
        Assert.True(WebPushValidation.Endpoint("https://fcm.googleapis.com/fcm/send/a", new WebPushConfiguration(), out _));
        Assert.True(WebPushValidation.Endpoint("https://one.push.apple.com/a", new WebPushConfiguration(), out _));
    }

    [Fact]
    public void EquivalentDnsNamesHaveOneEndpointIdentity()
    {
        Assert.True(WebPushValidation.Endpoint("https://FCM.GOOGLEAPIS.COM./fcm/send/a",
            new WebPushConfiguration(), out var first));
        Assert.True(WebPushValidation.Endpoint("https://fcm.googleapis.com/fcm/send/a",
            new WebPushConfiguration(), out var second));
        Assert.Equal(WebPushStore.EndpointKey(first.AbsoluteUri), WebPushStore.EndpointKey(second.AbsoluteUri));
        Assert.NotEqual(WebPushStore.EndpointKey(second.AbsoluteUri),
            WebPushStore.EndpointKey("https://fcm.googleapis.com/fcm/send/a?different=1"));
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("168.63.129.16")]
    [InlineData("10.0.0.1")]
    [InlineData("100.64.0.1")]
    [InlineData("::1")]
    [InlineData("::ffff:10.0.0.1")]
    [InlineData("fc00::1")]
    [InlineData("fe80::1")]
    [InlineData("2002:0a00:0001::1")]
    public void ProhibitedDestinationsAreRejected(string address)
    {
        Assert.False(WebPushValidation.PublicAddress(IPAddress.Parse(address)));
        Assert.True(WebPushValidation.PublicAddress(IPAddress.Parse("8.8.8.8")));
    }

    [Fact]
    public void SubscriptionAndVapidKeysMustBeValidCanonicalPoints()
    {
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var point = ecdh.ExportParameters(false).Q;
        var publicKey = Encode([4, ..point.X!, ..point.Y!]);
        var auth = Encode(RandomNumberGenerator.GetBytes(16));
        Assert.True(WebPushValidation.Keys(publicKey, auth));
        Assert.False(WebPushValidation.Keys(publicKey + "=", auth));
        Assert.False(WebPushValidation.Keys(Encode(new byte[65]), auth));
        Assert.False(WebPushValidation.Keys(publicKey, Encode(new byte[15])));

        using var signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pair = signing.ExportParameters(true);
        var vapid = Encode([4, ..pair.Q.X!, ..pair.Q.Y!]);
        Assert.True(WebPushValidation.VapidKeys(vapid, Encode(pair.D!)));
        Assert.False(WebPushValidation.VapidKeys(vapid, Encode(RandomNumberGenerator.GetBytes(32))));
    }

    [Fact]
    public async Task EndpointOwnershipAndVersionsRemainExclusive()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<TestContext>().UseSqlite(connection).Options;
        await using var context = new TestContext(options);
        await context.Database.EnsureCreatedAsync();
        var store = new WebPushStore(context);
        var user = Guid.NewGuid();
        var other = Guid.NewGuid();
        var first = Value(await store.Register(user, Guid.NewGuid(), "https://fcm.googleapis.com/a", "key", "auth", default));
        Assert.True((await store.Register(other, Guid.NewGuid(), first.Endpoint, "key", "auth", default)).IsNone());
        var second = Value(await store.Register(user, Guid.NewGuid(), first.Endpoint, "key2", "auth2", default));
        Assert.Equal(first.Id.Version + 1, second.Id.Version);
        Assert.False(await store.Disable(first.Id.Key, user, default, first.Id.Version));
        Assert.True(await store.Disable(second.Id.Key, user, default, second.Id.Version));
        Assert.Empty(await store.ForUser(user, default));
        Assert.True((await store.Register(other, Guid.NewGuid(), first.Endpoint, "key", "auth", default)).IsNone());
    }

    [Fact]
    public async Task SenderEncryptsPayloadWithVapidAndPropagatesExpiry()
    {
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var recipient = ecdh.ExportParameters(false).Q;
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pair = ecdsa.ExportParameters(true);
        var subscription = new WebPushSubscription(new(Guid.NewGuid(), 1), Guid.NewGuid(), Guid.NewGuid(),
            "https://fcm.googleapis.com/fcm/send/test", Encode([4, ..recipient.X!, ..recipient.Y!]),
            Encode(RandomNumberGenerator.GetBytes(16)), true);
        var settings = new WebPushConfiguration
        {
            Subject = "mailto:test@example.com",
            PublicKey = Encode([4, ..pair.Q.X!, ..pair.Q.Y!]),
            PrivateKey = Encode(pair.D!)
        };
        var handler = new CaptureHandler();
        using var client = new HttpClient(handler);
        var sender = new WebPushSender(client);
        await sender.Send(subscription, settings, default);
        Assert.Equal("aes128gcm", handler.Encoding);
        Assert.Equal("vapid", handler.Authentication);
        Assert.DoesNotContain("You have a new notification", System.Text.Encoding.UTF8.GetString(handler.Body));
        handler.Status = HttpStatusCode.Gone;
        var error = await Assert.ThrowsAsync<PushServiceClientException>(() => sender.Send(subscription, settings, default));
        Assert.Equal(HttpStatusCode.Gone, error.StatusCode);
    }

    [Fact]
    public async Task DeliveryAttemptTimeComesFromAudit()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var interceptor = new AuditSaveChangesInterceptor(
            () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System);
        var options = new DbContextOptionsBuilder<TestContext>().UseSqlite(connection)
            .AddInterceptors(interceptor).Options;
        await using var context = new TestContext(options);
        await context.Database.EnsureCreatedAsync();
        var store = new WebPushStore(context);
        var delivery = new WebPushDelivery(new(Guid.NewGuid(), 1), Guid.NewGuid(), Guid.NewGuid(), "sending", 1);
        Assert.True(await store.AppendDelivery(delivery, default));
        Assert.False((await store.DeliveryVersionTime(delivery, default)).IsNone());
    }

    private static string Encode(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class CaptureHandler : HttpMessageHandler
    {
        public string Encoding { get; private set; } = "";
        public string Authentication { get; private set; } = "";
        public byte[] Body { get; private set; } = [];
        public HttpStatusCode Status { get; set; } = HttpStatusCode.Created;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Encoding = request.Content!.Headers.ContentEncoding.Single();
            Authentication = request.Headers.Authorization!.Scheme;
            Body = await request.Content.ReadAsByteArrayAsync(cancellationToken);
            return new HttpResponseMessage(Status);
        }
    }

    private sealed class TestContext(DbContextOptions<TestContext> options) : AbstractCoreContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.ApplySqliteCoreProviderConventions();
        }
    }
}
