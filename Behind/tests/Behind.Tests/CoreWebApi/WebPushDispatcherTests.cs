using System.Net;
using System.Security.Cryptography;
using System.Text;
using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Database.Sqlite;
using Behind.Core.Domain;
using Behind.Core.WebApi;
using Behind.Core.WebApi.WebPush;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.CoreWebApi;

public sealed class WebPushDispatcherTests
{
    [Theory]
    [InlineData("expired-access", 1)]
    [InlineData("revoked", 0)]
    [InlineData("revoked-after-scan", 0)]
    [InlineData("revoked-before-send", 0)]
    [InlineData("switched-owner", 0)]
    [InlineData("expired-refresh", 0)]
    [InlineData("banned", 0)]
    [InlineData("pending-approval", 0)]
    [InlineData("not-found", 1)]
    [InlineData("gone", 1)]
    [InlineData("too-many", 1)]
    [InlineData("server-error", 1)]
    [InlineData("bad-request", 1)]
    [InlineData("send-http-error", 1)]
    [InlineData("send-cancelled", 1)]
    [InlineData("sent", 0)]
    [InlineData("cancelled", 0)]
    [InlineData("max-attempt", 0)]
    [InlineData("invalid-state", 0)]
    [InlineData("negative-attempt", 0)]
    [InlineData("retry-not-ready", 0)]
    [InlineData("sending-no-time", 0)]
    public async Task DeliveryRequiresLiveRefreshSessionAndCurrentOwner(string condition, int expected)
    {
        await using var fixture = await Fixture.Create(condition);
        await fixture.Dispatcher.DispatchOnce(fixture.Services, fixture.Settings, default);
        Assert.Equal(expected, fixture.Handler.Requests);
    }

    [Fact]
    public async Task PersistenceFailureAfterSendDoesNotRecordRetryableFailure()
    {
        await using var fixture = await Fixture.Create("expired-access", failCompletion: true);
        await Assert.ThrowsAsync<HttpRequestException>(
            () => fixture.Dispatcher.DispatchOnce(fixture.Services, fixture.Settings, default));
        Assert.Equal(1, fixture.Handler.Requests);
        fixture.Context.ChangeTracker.Clear();
        var delivery = Assert.Single(await fixture.Context.WebPushDeliveries.AsNoTracking().ToListAsync());
        Assert.Equal("sending", delivery.Status);
    }

    [Fact]
    public async Task BatchLimitAndSubscriptionScanContinueOnLaterPasses()
    {
        await using var fixture = await Fixture.Create("two-notifications");
        var settings = fixture.Settings with { BatchSize = 1, SubscriptionBatchSize = 1 };
        await fixture.Dispatcher.DispatchOnce(fixture.Services, settings, default);
        Assert.Equal(1, fixture.Handler.Requests);
        await fixture.Dispatcher.DispatchOnce(fixture.Services, settings, default);
        Assert.Equal(1, fixture.Handler.Requests);
        await fixture.Dispatcher.DispatchOnce(fixture.Services, settings, default);
        Assert.Equal(2, fixture.Handler.Requests);
    }

    private sealed class Fixture : IAsyncDisposable
    {
        private readonly SqliteConnection _connection;
        public readonly TestContext Context;
        public readonly ServiceProvider Services;
        public readonly CaptureHandler Handler;
        public readonly WebPushDispatcher Dispatcher;
        public readonly WebPushConfiguration Settings;

        private Fixture(SqliteConnection connection, TestContext context, ServiceProvider services,
            CaptureHandler handler, WebPushConfiguration settings)
        {
            _connection = connection;
            Context = context;
            Services = services;
            Handler = handler;
            Settings = settings;
            Dispatcher = new WebPushDispatcher(services.GetRequiredService<IServiceScopeFactory>(),
                new ConfigurationBuilder().Build(), NullLogger<WebPushDispatcher>.Instance);
        }

        public static async Task<Fixture> Create(string condition, bool failCompletion = false)
        {
            var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var options = new DbContextOptionsBuilder<TestContext>().UseSqlite(connection);
            if (failCompletion)
            {
                options.AddInterceptors(new CompletionFailure());
            }
            var context = new TestContext(options.Options);
            await context.Database.EnsureCreatedAsync();
            var userId = Guid.NewGuid();
            var sessionId = Guid.NewGuid();
            var user = new HumanUser();
            var now = DateTimeOffset.UtcNow;
            var session = new ValidSession(user,
                AccessToken.Create(user, now.AddHours(-2), TimeSpan.FromMinutes(1)),
                RefreshToken.Create(user, now.AddHours(-1),
                    condition == "expired-refresh" ? TimeSpan.FromMinutes(1) : TimeSpan.FromHours(2)),
                new RemoteAddress("127.0.0.1"), new UserAgent("test"));
            var sessions = Substitute.For<ISessionQueries>();
            var sessionResult = Some<(Session, Guid)>((session, condition == "switched-owner" ? Guid.NewGuid() : userId));
            var revoked = Some<(Session, Guid)>((new InvalidSession(None, Some(now)), userId));
            var calls = 0;
            sessions.TryFindByIdWithUserId(sessionId, Arg.Any<CancellationToken>())
                .Returns(_ => Task.FromResult(condition == "revoked"
                    || condition == "revoked-after-scan" && ++calls > 1
                    || condition == "revoked-before-send" && ++calls > 2 ? revoked : sessionResult));
            var bans = Substitute.For<IWallOfShameQueries>();
            var ban = condition == "banned"
                ? Some(new IWallOfShameQueries.ActiveBan("test", None))
                : None;
            bans.FindActiveBan(userId, Arg.Any<DateTimeOffset>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(ban));
            var approvals = Substitute.For<IUserApprovalQueries>();
            approvals.IsPending(userId, Arg.Any<CancellationToken>()).Returns(condition == "pending-approval");

            var store = new WebPushStore(context);
            var notifications = new NotificationStore(context);
            using var recipient = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
            var point = recipient.ExportParameters(false).Q;
            using var vapid = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var key = vapid.ExportParameters(true);
            var settings = new WebPushConfiguration
            {
                Subject = "mailto:test@example.com",
                PublicKey = Encode([4, ..key.Q.X!, ..key.Q.Y!]),
                PrivateKey = Encode(key.D!)
            };
            var subscription = await store.Register(userId, sessionId, "https://fcm.googleapis.com/fcm/send/test",
                Encode([4, ..point.X!, ..point.Y!]), Encode(RandomNumberGenerator.GetBytes(16)), default);
            var notificationId = await notifications.Raise(new ModuleNotification("core", "test:1", "test", "#/notifications",
                Some(userId), None));
            if (condition == "two-notifications")
            {
                await notifications.Raise(new ModuleNotification("core", "test:2", "test", "#/notifications",
                    Some(userId), None));
            }
            if (condition is "sent" or "cancelled" or "max-attempt" or "invalid-state" or "negative-attempt"
                or "retry-not-ready" or "sending-no-time")
            {
                var subscriptionId = subscription.Match(
                    () => throw new InvalidOperationException("Subscription should be registered."),
                    value => value.Id.Key);
                var status = condition switch
                {
                    "sent" => "sent",
                    "cancelled" => "cancelled",
                    "max-attempt" => "failed",
                    "invalid-state" => "mystery",
                    "negative-attempt" => "failed",
                    "sending-no-time" => "sending",
                    _ => "failed"
                };
                var attempts = condition == "max-attempt" ? 3 : condition == "negative-attempt" ? -1 : 1;
                var deliveryKey = new Guid(
                    SHA256.HashData(Encoding.UTF8.GetBytes(
                        $"{notificationId:D}:{subscriptionId:D}")).AsSpan(0, 16));
                var id = new VersionedKey<Guid>(deliveryKey, 1);
                await store.AppendDelivery(
                    new WebPushDeliveryDto(id, notificationId, subscriptionId, status, attempts),
                    default);
            }
            var access = Substitute.For<IAccessQueries>();
            access.GetUserAccess(userId, Arg.Any<CancellationToken>()).Returns(UserAccess.Empty);
            var order = Substitute.For<IModuleCreationOrder>();
            order.CreatedAtAsync<Notification>(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyDictionary<Guid, Option<DateTimeOffset>>>(
                    new Dictionary<Guid, Option<DateTimeOffset>>()));
            var inbox = new NotificationInbox(notifications, order, Substitute.For<IAuthorizationService>(),
                access, new ModuleAvailability(new ConfigurationBuilder().Build()), ModuleCatalog.Empty, [new BackgroundAccess()],
                context, new Behind.Core.Database.Queries.UserSettingQueries(context),
                new ConfigurationBuilder().Build(), TimeProvider.System);
            var handler = new CaptureHandler(condition);
            var services = new ServiceCollection()
                .AddSingleton(store).AddSingleton(sessions).AddSingleton(bans).AddSingleton(approvals)
                .AddSingleton(inbox).AddSingleton(new WebPushSender(new HttpClient(handler)))
                .BuildServiceProvider();
            return new Fixture(connection, context, services, handler, settings);
        }

        public async ValueTask DisposeAsync()
        {
            await Services.DisposeAsync();
            await Context.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }

    private sealed class BackgroundAccess : IModuleNotificationAccess
    {
        public string ModuleKey => "core";
        public Task<bool> CanRead(HttpContext http, Guid userId, ModuleNotification notification, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Background delivery must not invent an authenticated HTTP context.");
        public Task<bool> CanReadForUser(Guid userId, ModuleNotification notification, CancellationToken cancellationToken) =>
            Task.FromResult(true);
    }

    private sealed class CaptureHandler : HttpMessageHandler
    {
        private readonly string _condition;

        public CaptureHandler(string condition)
        {
            _condition = condition;
        }

        public int Requests { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            if (_condition == "send-http-error")
            {
                throw new HttpRequestException("Simulated HTTP failure.");
            }
            if (_condition == "send-cancelled")
            {
                throw new OperationCanceledException(cancellationToken);
            }
            var status = _condition switch
            {
                "not-found" => HttpStatusCode.NotFound,
                "gone" => HttpStatusCode.Gone,
                "too-many" => HttpStatusCode.TooManyRequests,
                "server-error" => HttpStatusCode.InternalServerError,
                "bad-request" => HttpStatusCode.BadRequest,
                _ => HttpStatusCode.Created
            };
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }

    private sealed class CompletionFailure : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<WebPushDelivery>()
                .Any(entry => entry.State == EntityState.Added && entry.Entity.Status == "sent"))
            {
                throw new HttpRequestException("Simulated storage failure.");
            }
            return ValueTask.FromResult(result);
        }
    }

    private static string Encode(byte[] value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private sealed class TestContext(DbContextOptions<TestContext> options) : AbstractCoreContext(options)
    {
        protected override void OnModelCreating(ModelBuilder builder)
        {
            base.OnModelCreating(builder);
            builder.ApplySqliteCoreProviderConventions();
        }
    }
}
