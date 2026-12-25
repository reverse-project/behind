using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Sqlite;
using Behind.Core.Domain;
using Behind.Core.WebApi.Identity;
using Behind.Core.WebApi.Middleware;
using Behind.Core.WebApi.WebPush;
using Behind.Tests.Helpers;
using Lib.Net.Http.WebPush;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Configuration;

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
    public void EndpointLengthAndAllowedHostPatternsAreEnforced()
    {
        var defaults = new WebPushConfiguration();
        Assert.False(WebPushValidation.Endpoint(null!, defaults, out _));
        Assert.False(WebPushValidation.Endpoint(" ", defaults, out _));
        Assert.False(WebPushValidation.Endpoint(new string('a', 4097), defaults, out _));
        Assert.False(WebPushValidation.Endpoint("https://fcm.googleapis.com/a", defaults with { EndpointMaxLength = 10 }, out _));
        Assert.False(WebPushValidation.Endpoint("https://fcm.googleapis.com/a", defaults with { AllowedHosts = [] }, out _));

        var restricted = defaults with { AllowedHosts = ["*.push.example", "exact.example"] };
        Assert.True(WebPushValidation.Endpoint("https://a.push.example/path", restricted, out _));
        Assert.True(WebPushValidation.Endpoint("https://a.b.push.example/path", restricted, out _));
        Assert.True(WebPushValidation.Endpoint("https://EXACT.EXAMPLE/path", restricted, out _));
        Assert.False(WebPushValidation.Endpoint("https://push.example/path", restricted, out _));
        Assert.False(WebPushValidation.Endpoint("https://push.example.evil/path", restricted, out _));
        Assert.False(WebPushValidation.Endpoint("https://sub.exact.example/path", restricted, out _));
    }

    [Theory]
    [InlineData("https://a.PUSH.EXAMPLE./path", true)]
    [InlineData("https://a.b.push.example:443/path?q=1", true)]
    [InlineData("https://push.example/path", false)]
    [InlineData("https://notpush.example/path", false)]
    [InlineData("https://a.push.example.evil/path", false)]
    [InlineData("https://exact.example./path", true)]
    [InlineData("https://sub.exact.example/path", false)]
    [InlineData("https://exact.example.evil/path", false)]
    [InlineData("https://[::1]/path", false)]
    public void EndpointHostMatchingRespectsLabelAndExactBoundaries(string value, bool expected)
    {
        var settings = new WebPushConfiguration { AllowedHosts = ["*.push.example", "exact.example"] };
        Assert.Equal(expected, WebPushValidation.Endpoint(value, settings, out var endpoint));
        if (expected)
        {
            Assert.False(endpoint.IdnHost.EndsWith('.'));
        }
        else
        {
            Assert.Null(endpoint);
        }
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
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("fc00::1")]
    [InlineData("fe80::1")]
    [InlineData("2002:0a00:0001::1")]
    public void PublicAndProhibitedDestinationsAreClassified(string address)
    {
        Assert.Equal(address == "::ffff:8.8.8.8", WebPushValidation.PublicAddress(IPAddress.Parse(address)));
        Assert.True(WebPushValidation.PublicAddress(IPAddress.Parse("8.8.8.8")));
    }

    [Theory]
    [InlineData("0.1.2.3", false)]
    [InlineData("172.15.255.255", true)]
    [InlineData("172.16.0.0", false)]
    [InlineData("172.31.255.255", false)]
    [InlineData("172.32.0.0", true)]
    [InlineData("192.0.2.1", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("198.18.0.1", false)]
    [InlineData("198.20.0.1", true)]
    [InlineData("198.51.100.1", false)]
    [InlineData("203.0.113.1", false)]
    [InlineData("223.255.255.255", true)]
    [InlineData("224.0.0.1", false)]
    [InlineData("2001:4860:4860::8888", true)]
    [InlineData("2001:db8::1", false)]
    [InlineData("2001:0:1::1", false)]
    [InlineData("fec0::1", false)]
    [InlineData("ff02::1", false)]
    [InlineData("::", false)]
    public void PublicAddressClassifiesReservedRanges(string address, bool expected) =>
        Assert.Equal(expected, WebPushValidation.PublicAddress(IPAddress.Parse(address)));

    [Theory]
    [InlineData("1.1.1.1", true)]
    [InlineData("9.255.255.255", true)]
    [InlineData("11.0.0.1", true)]
    [InlineData("126.255.255.255", true)]
    [InlineData("128.0.0.1", true)]
    [InlineData("169.253.255.255", true)]
    [InlineData("169.254.0.0", false)]
    [InlineData("169.255.255.255", true)]
    [InlineData("192.167.255.255", true)]
    [InlineData("192.169.0.1", true)]
    [InlineData("198.17.255.255", true)]
    [InlineData("198.19.255.255", false)]
    [InlineData("198.50.255.255", true)]
    [InlineData("198.51.100.0", false)]
    [InlineData("203.0.112.255", true)]
    [InlineData("203.0.113.255", false)]
    [InlineData("223.255.255.255", true)]
    [InlineData("240.0.0.1", false)]
    [InlineData("2606:4700:4700::1111", true)]
    [InlineData("2001:db8::1", false)]
    [InlineData("2001:4860::1", true)]
    [InlineData("3fff::1", false)]
    [InlineData("2001:2::1", false)]
    [InlineData("2001:0db8:0000::1", false)]
    [InlineData("2001:0d0b::1", true)]
    [InlineData("2001:20::1", true)]
    [InlineData("fd00::1", false)]
    [InlineData("ff02::1", false)]
    [InlineData("::2", false)]
    public void PublicAddressAdditionalBoundaries(string address, bool expected) =>
        Assert.Equal(expected, WebPushValidation.PublicAddress(IPAddress.Parse(address)));

    [Theory]
    [InlineData("100.63.255.255", true)]
    [InlineData("100.64.0.0", false)]
    [InlineData("100.127.255.255", false)]
    [InlineData("100.128.0.0", true)]
    [InlineData("168.63.129.15", true)]
    [InlineData("168.63.129.16", false)]
    [InlineData("168.63.129.17", true)]
    [InlineData("192.0.255.255", false)]
    [InlineData("192.1.0.0", true)]
    [InlineData("198.51.99.255", true)]
    [InlineData("198.51.100.255", false)]
    [InlineData("198.51.101.0", true)]
    [InlineData("203.0.114.0", true)]
    [InlineData("::ffff:100.64.0.0", false)]
    [InlineData("::ffff:100.128.0.0", true)]
    [InlineData("1fff:ffff::1", false)]
    [InlineData("2000::1", true)]
    [InlineData("2001:1f:ffff::1", false)]
    [InlineData("2001:20::1", true)]
    [InlineData("2001:db7:ffff::1", true)]
    [InlineData("2001:db8:ffff::1", false)]
    [InlineData("2001:db9::1", true)]
    [InlineData("2002:ffff::1", false)]
    [InlineData("2003::1", true)]
    [InlineData("3ffe:ffff:ffff::1", true)]
    [InlineData("3fff::", false)]
    [InlineData("3fff:fff:ffff::1", false)]
    [InlineData("3fff:1000::1", true)]
    [InlineData("4000::1", false)]
    public void PublicAddressRangeEdges(string address, bool expected) =>
        Assert.Equal(expected, WebPushValidation.PublicAddress(IPAddress.Parse(address)));

    [Theory]
    [InlineData("")]
    [InlineData("!")]
    [InlineData("abc=")]
    [InlineData("AA")]
    [InlineData("Zh==")]
    [InlineData("_w")]
    [InlineData("-w")]
    [InlineData("YQ")]
    [InlineData("YWE")]
    [InlineData("YWFh")]
    [InlineData("YWJjZA")]
    public void DecodeRejectsMalformedAndReturnsCanonicalValues(string value)
    {
        if (value is "YQ" or "YWE" or "YWFh" or "YWJjZA" or "_w" or "-w" or "AA")
        {
            Assert.NotEmpty(WebPushValidation.Decode(value));
            return;
        }

        Assert.Throws<FormatException>(() => WebPushValidation.Decode(value));
    }

    [Fact]
    public void SubscriptionAndVapidKeysMustBeValidCanonicalPoints()
    {
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var point = ecdh.ExportParameters(false).Q;
        var publicKey = Encode([4, ..point.X!, ..point.Y!]);
        var auth = Encode(RandomNumberGenerator.GetBytes(16));
        Assert.True(WebPushValidation.Keys(publicKey, auth));
        Assert.False(WebPushValidation.Keys("", auth));
        Assert.False(WebPushValidation.Keys(publicKey, ""));
        Assert.False(WebPushValidation.Keys(null!, auth));
        Assert.False(WebPushValidation.Keys(publicKey, null!));
        Assert.False(WebPushValidation.Keys(publicKey + "=", auth));
        Assert.False(WebPushValidation.Keys(Encode(new byte[65]), auth));
        Assert.False(WebPushValidation.Keys(publicKey, Encode(new byte[15])));
        Assert.False(WebPushValidation.Keys(new string('!', 87), auth));
        Assert.False(WebPushValidation.Keys(publicKey, new string('!', 22)));
        Assert.False(WebPushValidation.Keys(Encode([4, ..new byte[64]]), auth));

        using var signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pair = signing.ExportParameters(true);
        var vapid = Encode([4, ..pair.Q.X!, ..pair.Q.Y!]);
        Assert.True(WebPushValidation.VapidKeys(vapid, Encode(pair.D!)));
        Assert.False(WebPushValidation.VapidKeys("", Encode(pair.D!)));
        Assert.False(WebPushValidation.VapidKeys(vapid, ""));
        Assert.False(WebPushValidation.VapidKeys(null!, Encode(pair.D!)));
        Assert.False(WebPushValidation.VapidKeys(vapid, null!));
        Assert.False(WebPushValidation.VapidKeys(vapid, Encode(RandomNumberGenerator.GetBytes(32))));
        Assert.False(WebPushValidation.VapidKeys(Encode(new byte[65]), Encode(pair.D!)));
        Assert.False(WebPushValidation.VapidKeys(Encode([4, ..new byte[64]]), Encode(pair.D!)));
        Assert.False(WebPushValidation.VapidKeys(vapid, Encode(new byte[32])));
        Assert.False(WebPushValidation.VapidKeys(vapid, new string('!', 43)));
    }

    [Fact]
    public void Base64UrlDecoderRejectsEmptyMalformedAndNonCanonicalValues()
    {
        Assert.Throws<FormatException>(() => WebPushValidation.Decode(""));
        Assert.Throws<FormatException>(() => WebPushValidation.Decode("a!"));
        Assert.Throws<FormatException>(() => WebPushValidation.Decode("AB"));
        Assert.Equal(new byte[] { 0 }, WebPushValidation.Decode("AA"));
    }

    [Theory]
    [InlineData("Zg", "66")]
    [InlineData("Zm8", "666F")]
    [InlineData("Zm9v", "666F6F")]
    [InlineData("-_8", "FBFF")]
    public void DecodeAcceptsCanonicalBase64Url(string value, string expected) =>
        Assert.Equal(Convert.FromHexString(expected), WebPushValidation.Decode(value));

    [Theory]
    [InlineData("Z")]
    [InlineData("Zh")]
    [InlineData("Zm9")]
    [InlineData("Zg==")]
    [InlineData("+/8")]
    [InlineData("Zg\n")]
    public void DecodeRejectsNoncanonicalBase64Url(string value) =>
        Assert.Throws<FormatException>(() => WebPushValidation.Decode(value));

    [Fact]
    public void KeyValidationRejectsNoncanonicalAndInvalidCurveMaterial()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pair = key.ExportParameters(true);
        var otherPair = other.ExportParameters(true);
        var point = Encode([4, ..pair.Q.X!, ..pair.Q.Y!]);
        var scalar = Encode(pair.D!);
        var auth = Encode(new byte[16]);
        var invalidPoint = Encode([4, ..new byte[64]]);

        Assert.True(WebPushValidation.Keys(point, auth));
        Assert.True(WebPushValidation.VapidKeys(point, scalar));
        Assert.False(WebPushValidation.Keys(invalidPoint, auth));
        Assert.False(WebPushValidation.VapidKeys(invalidPoint, scalar));
        Assert.False(WebPushValidation.VapidKeys(point, Encode(otherPair.D!)));
        Assert.False(WebPushValidation.VapidKeys(point, Encode(Enumerable.Repeat((byte)255, 32).ToArray())));

        var noncanonicalAuth = auth[..^1] + "B";
        var noncanonicalScalar = scalar[..^1] +
            "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_"[
                "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_".IndexOf(scalar[^1]) + 1];
        Assert.False(WebPushValidation.Keys(point, noncanonicalAuth));
        Assert.False(WebPushValidation.VapidKeys(point, noncanonicalScalar));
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
    public async Task WebPushStoreCoversMissingFindDisabledAndListBranches()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<TestContext>().UseSqlite(connection).Options;
        await using var context = new TestContext(options);
        await context.Database.EnsureCreatedAsync();
        var store = new WebPushStore(context);
        var missingId = Guid.NewGuid();

        Assert.True((await store.Find(missingId, default)).IsNone());
        Assert.True((await store.FindDelivery(missingId, default)).IsNone());
        Assert.True((await store.DeliveryVersionTime(
            new WebPushDeliveryDto(new(missingId, 1), Guid.NewGuid(), Guid.NewGuid(), "sending", 1),
            default)).IsNone());
        Assert.False(await store.Disable(missingId, Guid.NewGuid(), default));
        Assert.Empty(await store.ForUser(Guid.NewGuid(), default));
        Assert.Empty(await store.Enabled(0, 10, default));

        var user = Guid.NewGuid();
        var first = Value(await store.Register(
            user, Guid.NewGuid(), "https://fcm.googleapis.com/missing-branches",
            "key", "auth", default));

        Assert.False(await store.Disable(first.Id.Key, Guid.NewGuid(), default));
        Assert.False(await store.Disable(first.Id.Key, user, default, first.Id.Version + 1));
        Assert.True(await store.Disable(first.Id.Key, user, default));
        Assert.False(await store.Disable(first.Id.Key, user, default));
        Assert.Empty(await store.Enabled(0, 10, default));
    }

    [Fact]
    public async Task SenderEncryptsPayloadWithVapidAndPropagatesExpiry()
    {
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var recipient = ecdh.ExportParameters(false).Q;
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pair = ecdsa.ExportParameters(true);
        var subscription = new WebPushSubscription("https://fcm.googleapis.com/fcm/send/test", Encode([4, ..recipient.X!, ..recipient.Y!]),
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
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.Send(subscription with { Endpoint = "ftp://example.com/push" }, settings, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sender.Send(subscription with { Auth = "invalid" }, settings, default));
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
        var delivery = new WebPushDeliveryDto(new(Guid.NewGuid(), 1), Guid.NewGuid(), Guid.NewGuid(), "sending", 1);
        Assert.True(await store.AppendDelivery(delivery, default));
        Assert.False((await store.DeliveryVersionTime(delivery, default)).IsNone());
    }

    [Fact]
    public async Task PushEndpointsRejectMissingSessionAndDisabledConfiguration()
    {
        var user = new HumanUser();
        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var now = DateTimeOffset.UtcNow;
        var access = AccessToken.Create(user, now, TimeSpan.FromHours(1));
        var session = new ValidSession(user, access,
            RefreshToken.Create(user, now, TimeSpan.FromHours(1)), "127.0.0.1", "test");
        var queries = Substitute.For<ISessionQueries>();
        queries.TryFindByIdWithUserId(sessionId, Arg.Any<CancellationToken>())
            .Returns(Some<(Session, Guid)>((session, userId)));

        var anonymous = new DefaultHttpContext();
        Assert.IsType<UnauthorizedHttpResult>(
            await NotificationPushEndpoints.Config(anonymous, queries,
                new ConfigurationBuilder().Build()));

        var signedIn = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(SessionClaimTypes.SessionId, sessionId.ToString()),
                new Claim(SessionClaimTypes.TokenNonce, access.Nonce.ToString())
            ], "test"))
        };
        var disabled = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Backend:Notifications:Enabled"] = "false" }).Build();
        var pushConfig = Assert.IsType<Ok<NotificationPushEndpoints.PushConfig>>(
            await NotificationPushEndpoints.Config(signedIn, queries, disabled));
        Assert.False(pushConfig.Value!.Enabled);
    }

    [Fact]
    public async Task SubscribeValidatesConfigurationRequestAndEndpointOwnership()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<TestContext>().UseSqlite(connection).Options;
        await using var context = new TestContext(options);
        await context.Database.EnsureCreatedAsync();
        var store = new WebPushStore(context);
        var (http, queries, userId, sessionId) = SignedIn();
        var validConfiguration = PushConfiguration();
        var validKeys = SubscriptionKeys();
        var anonymous = new DefaultHttpContext();
        var noSession = Substitute.For<ISessionQueries>();
        Assert.IsType<UnauthorizedHttpResult>(
            await NotificationPushEndpoints.List(anonymous, noSession, store));
        Assert.IsType<UnauthorizedHttpResult>(
            await NotificationPushEndpoints.Subscribe(
                new("https://fcm.googleapis.com/a", validKeys), anonymous, noSession, store, validConfiguration));
        Assert.IsType<UnauthorizedHttpResult>(
            await NotificationPushEndpoints.Delete(Guid.NewGuid(), 1, anonymous, noSession, store));

        var configResult = Assert.IsType<Ok<NotificationPushEndpoints.PushConfig>>(
            await NotificationPushEndpoints.Config(http, queries, validConfiguration));
        Assert.True(configResult.Value!.Enabled);
        Assert.Equal(60, configResult.Value.PollIntervalSeconds);
        var invalidConfigResult = Assert.IsType<Ok<NotificationPushEndpoints.PushConfig>>(
            await NotificationPushEndpoints.Config(http, queries, PushConfiguration("ftp://invalid.example")));
        Assert.False(invalidConfigResult.Value!.Enabled);
        Assert.Equal("", invalidConfigResult.Value.PublicKey);

        var disabled = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["Backend:Notifications:Enabled"] = "false" }).Build();
        Assert.Equal(StatusCodes.Status503ServiceUnavailable,
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.StatusCodeHttpResult>(
                await NotificationPushEndpoints.Subscribe(
                    new("https://fcm.googleapis.com/a", validKeys), http, queries, store, disabled)).StatusCode);
        Assert.IsType<BadRequest>(await NotificationPushEndpoints.Subscribe(
            null!, http, queries, store, validConfiguration));
        Assert.IsType<BadRequest>(await NotificationPushEndpoints.Subscribe(
            new("https://fcm.googleapis.com/a", null!), http, queries, store, validConfiguration));
        Assert.IsType<BadRequest>(await NotificationPushEndpoints.Subscribe(
            new("https://not-allowed.example/a", validKeys), http, queries, store, validConfiguration));
        Assert.IsType<BadRequest>(await NotificationPushEndpoints.Subscribe(
            new("https://fcm.googleapis.com/a", new("bad", "bad")), http, queries, store, validConfiguration));

        var otherUserId = Guid.NewGuid();
        Assert.False((await store.Register(otherUserId, Guid.NewGuid(), "https://fcm.googleapis.com/owned",
            validKeys.P256dh, validKeys.Auth, default)).IsNone());
        Assert.IsType<Conflict>(await NotificationPushEndpoints.Subscribe(
            new("https://fcm.googleapis.com/owned", validKeys), http, queries, store, validConfiguration));
        Assert.Equal(StatusCodes.Status503ServiceUnavailable,
            Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.StatusCodeHttpResult>(
                await NotificationPushEndpoints.Subscribe(
                    new("https://fcm.googleapis.com/a", validKeys), http, queries, store,
                    PushConfiguration("ftp://invalid.example"))).StatusCode);
        var result = Assert.IsType<Ok<NotificationPushEndpoints.PushSubscriptionResult>>(
            await NotificationPushEndpoints.Subscribe(
                new("https://fcm.googleapis.com/new", validKeys), http, queries, store, validConfiguration));
        Assert.Equal(WebPushStore.EndpointKey("https://fcm.googleapis.com/new"), result.Value!.Id);
        Assert.Equal((userId, sessionId), (await store.Find(result.Value.Id, default))
            .Match(() => (Guid.Empty, Guid.Empty), item => (item.UserId, item.SessionId)));
    }

    [Fact]
    public async Task SubscriptionListAndDeleteRespectIdentityAndVersion()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<TestContext>().UseSqlite(connection).Options;
        await using var context = new TestContext(options);
        await context.Database.EnsureCreatedAsync();
        var store = new WebPushStore(context);
        var (http, queries, userId, sessionId) = SignedIn();
        var keys = SubscriptionKeys();
        var subscription = Value(await store.Register(userId, sessionId,
            "https://fcm.googleapis.com/listed", keys.P256dh, keys.Auth, default));

        var list = Assert.IsType<Ok<NotificationPushEndpoints.PushSubscriptionItem[]>>(
            await NotificationPushEndpoints.List(http, queries, store));
        Assert.Equal(subscription.Id.Key, Assert.Single(list.Value!).Id);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
        Assert.IsType<NotFound>(await NotificationPushEndpoints.Delete(
            Guid.NewGuid(), 1, http, queries, store));

        var (foreignHttp, foreignQueries, _, _) = SignedIn(Guid.NewGuid());
        Assert.IsType<NotFound>(await NotificationPushEndpoints.Delete(
            subscription.Id.Key, subscription.Id.Version, foreignHttp, foreignQueries, store));
        Assert.IsType<Conflict>(await NotificationPushEndpoints.Delete(
            subscription.Id.Key, subscription.Id.Version + 1, http, queries, store));
        Assert.IsType<NoContent>(await NotificationPushEndpoints.Delete(
            subscription.Id.Key, subscription.Id.Version, http, queries, store));
        Assert.IsType<Conflict>(await NotificationPushEndpoints.Delete(
            subscription.Id.Key, subscription.Id.Version, http, queries, store));
        Assert.Empty(Assert.IsType<Ok<NotificationPushEndpoints.PushSubscriptionItem[]>>(
            await NotificationPushEndpoints.List(http, queries, store)).Value!);
    }

    [Fact]
    public async Task WebPushStore_RegisterFindDisableAndListCoverLifecycleBranches()
    {
        using var factory = new TestDbContextFactory();
        await using var context = factory.CreateContext();
        var store = new WebPushStore(context);
        var userId = Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var endpoint = "https://fcm.googleapis.com/webpush-store";

        Assert.True((await store.Find(Guid.NewGuid(), default)).Match(() => true, _ => false));
        var subscription = Value(await store.Register(
            userId, sessionId, endpoint, "p256dh", "auth", default));
        Assert.True((await store.Find(subscription.Id.Key, default)).Match(() => false, _ => true));
        Assert.Single(await store.ForUser(userId, default));
        Assert.Single(await store.Enabled(0, 20, default));

        Assert.False(await store.Disable(subscription.Id.Key, Guid.NewGuid(), default));
        Assert.False(await store.Disable(subscription.Id.Key, userId, default, subscription.Id.Version + 1));
        Assert.True(await store.Disable(subscription.Id.Key, userId, default));
        Assert.Empty(await store.ForUser(userId, default));

        var conflict = await store.Register(
            Guid.NewGuid(), sessionId, endpoint, "p256dh", "auth", default);
        Assert.True(conflict.Match(() => true, _ => false));
    }

    [Fact]
    public async Task StoreFindsLatestVersionsAndDeliveryTimeIsForExactVersion()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<TestContext>().UseSqlite(connection).Options;
        await using var context = new TestContext(options);
        await context.Database.EnsureCreatedAsync();
        var store = new WebPushStore(context);
        var subscription = Value(await store.Register(Guid.NewGuid(), Guid.NewGuid(),
            "https://fcm.googleapis.com/find-latest", "first", "auth", default));
        var updated = subscription with { Id = new(subscription.Id.Key, 2), P256dh = "second" };
        Assert.True(await store.Append(updated, default));
        var delivery = new WebPushDeliveryDto(new(Guid.NewGuid(), 1), Guid.NewGuid(), subscription.Id.Key, "sending", 1);
        var delivered = delivery with { Id = new(delivery.Id.Key, 2), Status = "sent", Attempts = 2 };
        Assert.True(await store.AppendDelivery(delivery, default));
        Assert.True(await store.AppendDelivery(delivered, default));
        var firstTime = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var lastTime = firstTime.AddMinutes(2);
        context.AuditLogEntries.AddRange(
            new AuditLogEntry(nameof(WebPushDelivery), $"{delivery.Id.Key}:1", new AuditLogEntry.Created(), firstTime),
            new AuditLogEntry(nameof(WebPushDelivery), $"{delivery.Id.Key}:1", new AuditLogEntry.Updated([]), lastTime),
            new AuditLogEntry(nameof(WebPushDelivery), $"{delivery.Id.Key}:2", new AuditLogEntry.Created(), firstTime.AddMinutes(1)));
        await context.SaveChangesAsync();

        Assert.Equal(updated, Value(await store.Find(subscription.Id.Key, default)));
        Assert.Equal(delivered, Value(await store.FindDelivery(delivery.Id.Key, default)));
        Assert.Equal(lastTime, Value(await store.DeliveryVersionTime(delivery, default)));
        Assert.Equal(firstTime.AddMinutes(1), Value(await store.DeliveryVersionTime(delivered, default)));
        Assert.True((await store.DeliveryVersionTime(delivery with { Id = new(delivery.Id.Key, 3) }, default)).IsNone());
    }

    [Fact]
    public async Task DuplicateAppendsReturnFalseAndDetachFailedEntriesAndAudits()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var interceptor = new AuditSaveChangesInterceptor(
            () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System);
        var options = new DbContextOptionsBuilder<TestContext>().UseSqlite(connection).AddInterceptors(interceptor).Options;
        await using var context = new TestContext(options);
        await context.Database.EnsureCreatedAsync();
        var store = new WebPushStore(context);
        var subscription = Value(await store.Register(Guid.NewGuid(), Guid.NewGuid(),
            "https://fcm.googleapis.com/duplicate", "key", "auth", default));
        var delivery = new WebPushDeliveryDto(new(Guid.NewGuid(), 1), Guid.NewGuid(), subscription.Id.Key, "sending", 1);
        Assert.True(await store.AppendDelivery(delivery, default));
        context.ChangeTracker.Clear();

        Assert.False(await store.Append(subscription with { Auth = "different" }, default));
        Assert.False(await store.AppendDelivery(delivery with { Status = "different" }, default));
        Assert.DoesNotContain(context.ChangeTracker.Entries(), e => e.State == EntityState.Added);
        Assert.Equal(subscription, Value(await store.Find(subscription.Id.Key, default)));
        Assert.Equal(delivery, Value(await store.FindDelivery(delivery.Id.Key, default)));

        var invalidSubscription = subscription with { Id = new(Guid.NewGuid(), 1), Endpoint = null! };
        await Assert.ThrowsAsync<DbUpdateException>(() => store.Append(invalidSubscription, default));
        var invalidDelivery = delivery with { Id = new(Guid.NewGuid(), 1), Status = null! };
        await Assert.ThrowsAsync<DbUpdateException>(() => store.AppendDelivery(invalidDelivery, default));
        Assert.DoesNotContain(context.ChangeTracker.Entries(), e => e.State == EntityState.Added);
    }

    [Fact]
    public async Task DisableReturnsFalseWhenAnotherWriterAppendsSameVersion()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<TestContext>().UseSqlite(connection).Options;
        await using var writer = new TestContext(options);
        await writer.Database.EnsureCreatedAsync();
        var store = new WebPushStore(writer);
        var subscription = Value(await store.Register(Guid.NewGuid(), Guid.NewGuid(),
            "https://fcm.googleapis.com/disable-race", "key", "auth", default));

        await using var racing = new TestContext(options);
        racing.BeforeSave = async () =>
        {
            await using var concurrent = new TestContext(options);
            Assert.True(await new WebPushStore(concurrent).Append(
                subscription with { Id = new(subscription.Id.Key, 2), Auth = "concurrent" }, default));
        };
        Assert.False(await new WebPushStore(racing).Disable(subscription.Id.Key, subscription.UserId, default));
        var current = Value(await store.Find(subscription.Id.Key, default));
        Assert.True(current.Enabled);
        Assert.Equal(2, current.Id.Version);
        Assert.Equal("concurrent", current.Auth);
    }

    private static (DefaultHttpContext Http, ISessionQueries Queries, Guid UserId, Guid SessionId) SignedIn(Guid? userId = null)
    {
        var actualUserId = userId ?? Guid.NewGuid();
        var sessionId = Guid.NewGuid();
        var user = new HumanUser();
        var now = DateTimeOffset.UtcNow;
        var access = AccessToken.Create(user, now, TimeSpan.FromHours(1));
        var session = new ValidSession(user, access,
            RefreshToken.Create(user, now, TimeSpan.FromHours(1)), "127.0.0.1", "test");
        var queries = Substitute.For<ISessionQueries>();
        queries.TryFindByIdWithUserId(sessionId, Arg.Any<CancellationToken>())
            .Returns(Some<(Session, Guid)>((session, actualUserId)));
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([
                new Claim(SessionClaimTypes.SessionId, sessionId.ToString()),
                new Claim(SessionClaimTypes.TokenNonce, access.Nonce.ToString())
            ], "test"))
        };
        return (http, queries, actualUserId, sessionId);
    }

    private static IConfiguration PushConfiguration(string subject = "mailto:test@example.com")
    {
        using var signing = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var pair = signing.ExportParameters(true);
        var values = new Dictionary<string, string?>
        {
            ["Backend:Notifications:Enabled"] = "true",
            ["Backend:Notifications:WebPush:Enabled"] = "true",
            ["Backend:Notifications:WebPush:Subject"] = subject,
            ["Backend:Notifications:WebPush:PublicKey"] = Encode([4, ..pair.Q.X!, ..pair.Q.Y!]),
            ["Backend:Notifications:WebPush:PrivateKey"] = Encode(pair.D!)
        };
        return new ConfigurationBuilder().AddInMemoryCollection(values).Build();
    }

    private static NotificationPushEndpoints.PushKeys SubscriptionKeys()
    {
        using var ecdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var point = ecdh.ExportParameters(false).Q;
        return new(Encode([4, ..point.X!, ..point.Y!]), Encode(RandomNumberGenerator.GetBytes(16)));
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
        public Func<Task>? BeforeSave { get; set; }

        public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
        {
            if (BeforeSave is not null)
            {
                await BeforeSave();
            }
            return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
        }

        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.ApplySqliteCoreProviderConventions();
        }
    }
}
