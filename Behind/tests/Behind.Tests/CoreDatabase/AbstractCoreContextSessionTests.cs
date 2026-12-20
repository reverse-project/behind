using Behind.Core.Database.Commands;
using Behind.Core.Database.Queries;
using Behind.Tests.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Behind.Tests.CoreDatabase;

public sealed class AbstractCoreContextSessionTests : IDisposable
{
    [Fact]
    public async Task InvalidatingWithUnsupportedOrUnknownHumanActorIsRejected()
    {
        Guid sessionId;
        await using (var seed = _factory.CreateContext())
        {
            sessionId = await DatabaseSeedHelper.SeedSessionAsync(seed, ExpiredSession(), BuiltInEntityIds.GuestUserId);
        }

        await using var context = _factory.CreateContext();
        var sessions = (IRepository<Session, Guid>)context;
        Assert.Throws<ArgumentException>(() => sessions.Update(sessionId,
            new InvalidSession(Some<User>(new BannedUser()), None)));
        var missing = new HumanUser("Missing", [new Email("missing@example.test")], None);
        Assert.Throws<InvalidOperationException>(() => sessions.Update(sessionId,
            new InvalidSession(Some<User>(missing), None)));
    }

    [Fact]
    public async Task InvalidatingSessionUsesPersistedHumanIdWithoutLookingUpEmail()
    {
        Guid sessionId;
        Guid actorId;
        await using (var seed = _factory.CreateContext())
        {
            actorId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "actual@example.test");
            sessionId = await DatabaseSeedHelper.SeedSessionAsync(seed, ExpiredSession(), BuiltInEntityIds.GuestUserId);
        }
        await using (var write = _factory.CreateContext())
        {
            var actor = new HumanUser("Actor", [new Email("actual@example.test")], None);
            ((IRepository<Session, Guid>)write).Update(sessionId, new InvalidSession(Some<User>(actor), None));
            await write.SaveChangesAsync();
        }
        await using var read = _factory.CreateContext();
        Assert.Equal(actorId, await read.Sessions.Select(s => EF.Property<Guid?>(s, "InvalidatedById")).SingleAsync());
    }

    [Fact]
    public void UpdatingMissingHumanUserIsRejected()
    {
        using var context = _factory.CreateContext();
        var user = new HumanUser("Missing", [new Email("missing@example.test")], None);
        Assert.Throws<InvalidOperationException>(() => ((IRepository<HumanUser, Guid>)context).Update(Guid.NewGuid(), user));
    }

    private readonly TestDbContextFactory _factory = new();
    private static readonly DateTimeOffset IssuedAt = new(2001, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public void Dispose() => _factory.Dispose();

    private static ValidSession ExpiredSession() =>
        new(
            AccessToken.Create(new GuestUser(None), IssuedAt, TimeSpan.FromMinutes(1)),
            RefreshToken.Create(new GuestUser(None), IssuedAt, TimeSpan.FromMinutes(2)),
            "127.0.0.1",
            "context-session-test");

    [Fact]
    public async Task MissingSessionAndInvalidAggregateOperationsAreRejected()
    {
        await using var context = _factory.CreateContext();
        IRepository<Session, Guid> repository = context;
        var missing = Guid.NewGuid();
        var invalid = new InvalidSession(None, Some(IssuedAt));

        Assert.Equal(None, await repository.TryFindAsync(missing));
        Assert.Throws<ArgumentException>(() => context.GetKey(invalid));
        await Assert.ThrowsAsync<ArgumentException>(() => repository.AddAsync(invalid));
        Assert.Throws<ArgumentException>(() => repository.Delete(invalid));
        Assert.Throws<InvalidOperationException>(() => repository.Update(missing, ExpiredSession()));
        Assert.Throws<InvalidOperationException>(() => repository.Update(missing, invalid));
        Assert.Throws<ArgumentException>(() => repository.Update(missing, new InvalidSession(None, None)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InvalidatingSessionPersistsOptionalActorAndTimestamp(bool withActor)
    {
        Guid id;
        await using (var seed = _factory.CreateContext())
        {
            id = await DatabaseSeedHelper.SeedSessionAsync(seed, ExpiredSession(), BuiltInEntityIds.GuestUserId);
        }

        await using (var write = _factory.CreateContext())
        {
            var invalid = withActor
                ? new InvalidSession(Some<User>(new SystemUser(None)), None)
                : new InvalidSession(None, Some(IssuedAt));
            ((IRepository<Session, Guid>)write).Update(id, invalid);
            await write.SaveChangesAsync();
        }

        await using var read = _factory.CreateContext();
        var result = Assert.IsType<InvalidSession>((await ((IRepository<Session, Guid>)read).TryFindAsync(id))
            .Match(() => throw new InvalidOperationException(), value => value));
        Assert.Equal(withActor ? None : Some(IssuedAt), result.InvalidatedAt);
        if (withActor)
        {
            Assert.IsType<SystemUser>(result.InvalidatedBy.Match(
                () => throw new InvalidOperationException(), user => user));
        }
        else
        {
            Assert.Equal(None, result.InvalidatedBy);
        }
    }

    [Fact]
    public async Task SessionQueriesDistinguishMissingPlainAndImpersonatedSessions()
    {
        Guid userId;
        Guid plainId;
        Guid impersonatedId;
        await using (var seed = _factory.CreateContext())
        {
            await DatabaseSeedHelper.EnsureBuiltInUsersAsync(seed);
            userId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "session-query@example.test");
            var commands = new SessionCommands(seed);
            plainId = await commands.CreateForUserId(userId, ExpiredSession());
            impersonatedId = await commands.CreateImpersonation(BuiltInEntityIds.GuestUserId, userId, ExpiredSession());
        }

        await using var read = _factory.CreateContext();
        var queries = new SessionQueries(read);
        Assert.Equal(None, await queries.TryFindByIdWithUserId(Guid.NewGuid()));
        var plain = (await queries.TryFindByIdWithUserId(plainId))
            .Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal(userId, plain.UserId);
        Assert.Equal(None, Assert.IsType<ValidSession>(plain.Session).Impersonator);

        var stored = Assert.IsType<ValidSession>((await ((IRepository<Session, Guid>)read).TryFindAsync(impersonatedId))
            .Match(() => throw new InvalidOperationException(), value => value));
        Assert.IsType<GuestUser>(stored.Impersonator.Match(
            () => throw new InvalidOperationException(), value => value));
        var impersonated = (await queries.TryFindByIdWithUserId(impersonatedId))
            .Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal(userId, impersonated.UserId);
        Assert.IsType<GuestUser>(Assert.IsType<ValidSession>(impersonated.Session).Impersonator.Match(
            () => throw new InvalidOperationException(), value => value));
    }

    [Fact]
    public async Task RepositoryRestoresExpiredTokensWithoutTreatingThemAsInvalidated()
    {
        var original = ExpiredSession();
        Guid id;
        await using (var seed = _factory.CreateContext())
        {
            id = await DatabaseSeedHelper.SeedSessionAsync(seed, original, BuiltInEntityIds.SystemUserId);
        }

        await using var read = _factory.CreateContext();
        IRepository<Session, Guid> repository = read;
        var found = (await repository.TryFindAsync(id)).Match(
            () => throw new InvalidOperationException("Session not found."), value => value);
        var session = Assert.IsType<ValidSession>(found);
        Assert.Equal(original.AccessToken.ExpiresAt, session.AccessToken.ExpiresAt);
        Assert.Equal(original.RefreshToken.ExpiresAt, session.RefreshToken.ExpiresAt);
        Assert.Equal(original.AccessToken.Nonce, session.AccessToken.Nonce);
        Assert.Equal(original.RefreshToken.Nonce, session.RefreshToken.Nonce);
        Assert.IsType<SystemUser>(session.AccessToken.User);
        Assert.Equal(None, session.Impersonator);
        Assert.Equal(None, session.FamilyPrimaryUser);
        Assert.Equal(None, session.FamilyManagerUser);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepositoryRestoresInvalidationWithOptionalActorAndTimestamp(bool withActor)
    {
        Guid id;
        await using (var seed = _factory.CreateContext())
        {
            id = await DatabaseSeedHelper.SeedSessionAsync(seed, ExpiredSession(), BuiltInEntityIds.SystemUserId,
                withActor ? BuiltInEntityIds.SystemUserId : null, withActor ? null : IssuedAt);
        }

        await using var read = _factory.CreateContext();
        IRepository<Session, Guid> repository = read;
        var found = (await repository.TryFindAsync(id)).Match(
            () => throw new InvalidOperationException("Session not found."), value => value);
        var invalid = Assert.IsType<InvalidSession>(found);
        Assert.Equal(withActor ? None : Some(IssuedAt), invalid.InvalidatedAt);
        if (withActor)
        {
            Assert.IsType<SystemUser>(invalid.InvalidatedBy.Match(
                () => throw new InvalidOperationException("Invalidator not found."), user => user));
        }
        else
        {
            Assert.Equal(None, invalid.InvalidatedBy);
        }
    }

    [Fact]
    public async Task ReplacingImpersonationSessionPreservesItsActorAndResolvesBothTokenUsers()
    {
        Guid targetId;
        Guid impersonatorId;
        Guid sessionId;
        await using (var seed = _factory.CreateContext())
        {
            targetId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "context-target@example.test");
            impersonatorId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "context-actor@example.test");
            sessionId = await new SessionCommands(seed).CreateImpersonation(impersonatorId, targetId, ExpiredSession());
        }

        var replacement = ExpiredSession();
        await using (var write = _factory.CreateContext())
        {
            IRepository<Session, Guid> repository = write;
            repository.Update(sessionId, replacement);
            await write.SaveChangesAsync();
        }

        await using var read = _factory.CreateContext();
        IRepository<Session, Guid> reader = read;
        var session = Assert.IsType<ValidSession>((await reader.TryFindAsync(sessionId)).Match(
            () => throw new InvalidOperationException("Session not found."), value => value));
        Assert.Equal("context-target@example.test", Assert.IsType<HumanUser>(session.User).Emails.Single().Value);
        var actor = session.Impersonator.Match(
            () => throw new InvalidOperationException("Impersonator not found."), value => value);
        Assert.Equal("context-actor@example.test", Assert.IsType<HumanUser>(actor).Emails.Single().Value);
        Assert.Equal(session.User, session.AccessToken.User);
        Assert.Equal(session.User, session.RefreshToken.User);
        Assert.Equal(replacement.AccessToken.Nonce, session.AccessToken.Nonce);
        Assert.Equal(replacement.RefreshToken.Nonce, session.RefreshToken.Nonce);
        Assert.Equal(impersonatorId, await read.Sessions.Select(s => EF.Property<Guid?>(s, "ImpersonatorId")).SingleAsync());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task FamilyIdsSurviveReplacementIndependently(bool hasPrimary, bool hasManager)
    {
        var primary = Guid.NewGuid();
        var manager = Guid.NewGuid();
        var original = ExpiredSession() with
        {
            FamilyPrimaryUser = hasPrimary ? Some<User>(new UnknownUser(primary)) : None,
            FamilyManagerUser = hasManager ? Some<User>(new UnknownUser(manager)) : None
        };
        Guid id;
        await using (var seed = _factory.CreateContext())
        {
            id = await DatabaseSeedHelper.SeedSessionAsync(seed, original, BuiltInEntityIds.GuestUserId);
        }

        await using (var write = _factory.CreateContext())
        {
            ((IRepository<Session, Guid>)write).Update(id, ExpiredSession());
            await write.SaveChangesAsync();
        }

        await using var read = _factory.CreateContext();
        var session = Assert.IsType<ValidSession>((await ((IRepository<Session, Guid>)read).TryFindAsync(id))
            .Match(() => throw new InvalidOperationException(), value => value));
        Assert.Equal(hasPrimary ? Some<User>(new UnknownUser(primary)) : None, session.FamilyPrimaryUser);
        Assert.Equal(hasManager ? Some<User>(new UnknownUser(manager)) : None, session.FamilyManagerUser);
        Assert.IsType<GuestUser>(session.User);
        Assert.Equal(session.User, session.AccessToken.User);
        Assert.Equal(session.User, session.RefreshToken.User);
    }

    [Fact]
    public async Task ReplacingInvalidatedSessionDoesNotReactivateIt()
    {
        Guid id;
        await using (var seed = _factory.CreateContext())
        {
            id = await DatabaseSeedHelper.SeedSessionAsync(seed, ExpiredSession(), BuiltInEntityIds.GuestUserId,
                BuiltInEntityIds.SystemUserId, IssuedAt);
        }

        await using (var write = _factory.CreateContext())
        {
            ((IRepository<Session, Guid>)write).Update(id, ExpiredSession());
            await write.SaveChangesAsync();
        }

        await using var read = _factory.CreateContext();
        var invalid = Assert.IsType<InvalidSession>((await ((IRepository<Session, Guid>)read).TryFindAsync(id))
            .Match(() => throw new InvalidOperationException(), value => value));
        Assert.Equal(Some(IssuedAt), invalid.InvalidatedAt);
        Assert.IsType<SystemUser>(invalid.InvalidatedBy.Match(() => throw new InvalidOperationException(), user => user));
    }

    [Fact]
    public async Task DeletingSessionByKeyLeavesOtherSessionAndSharedUserAgent()
    {
        Guid first;
        Guid second;
        await using (var seed = _factory.CreateContext())
        {
            first = await DatabaseSeedHelper.SeedSessionAsync(seed, ExpiredSession(), BuiltInEntityIds.GuestUserId);
            second = await DatabaseSeedHelper.SeedSessionAsync(seed, ExpiredSession(), BuiltInEntityIds.GuestUserId);
        }

        await using (var write = _factory.CreateContext())
        {
            await ((IRepository<Session, Guid>)write).DeleteAsync(first);
            await ((IRepository<Session, Guid>)write).DeleteAsync(Guid.NewGuid());
            await write.SaveChangesAsync();
        }

        await using var read = _factory.CreateContext();
        var repository = (IRepository<Session, Guid>)read;
        Assert.Equal(None, await repository.TryFindAsync(first));
        Assert.IsType<ValidSession>((await repository.TryFindAsync(second))
            .Match(() => throw new InvalidOperationException(), value => value));
        Assert.Single(await read.UserAgents.Where(agent => agent.Value == "context-session-test").ToListAsync());
    }

    [Fact]
    public async Task HumanInvalidatorIsResolvedFromEmailWhenNotTracked()
    {
        Guid sessionId;
        Guid actorId;
        await using (var seed = _factory.CreateContext())
        {
            actorId = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "session-invalidator@example.test");
            sessionId = await DatabaseSeedHelper.SeedSessionAsync(seed, ExpiredSession(), BuiltInEntityIds.GuestUserId);
        }

        await using (var write = _factory.CreateContext())
        {
            var actor = new HumanUser("Actor", [new Email("session-invalidator@example.test")], None);
            ((IRepository<Session, Guid>)write).Update(sessionId, new InvalidSession(Some<User>(actor), Some(IssuedAt)));
            await write.SaveChangesAsync();
        }

        await using var read = _factory.CreateContext();
        Assert.Equal(actorId, await read.Sessions.Select(s => EF.Property<Guid?>(s, "InvalidatedById")).SingleAsync());
        var invalid = Assert.IsType<InvalidSession>((await ((IRepository<Session, Guid>)read).TryFindAsync(sessionId))
            .Match(() => throw new InvalidOperationException(), value => value));
        var restoredActor = Assert.IsType<HumanUser>(invalid.InvalidatedBy.Match(
            () => throw new InvalidOperationException(), value => value));
        Assert.Equal("session-invalidator@example.test", restoredActor.Emails.Single().Value);
        Assert.Equal(Some(IssuedAt), invalid.InvalidatedAt);
    }

    [Fact]
    public async Task InvalidatingImpersonatedSessionRestoresBothInvalidationFields()
    {
        Guid id;
        await using (var seed = _factory.CreateContext())
        {
            await DatabaseSeedHelper.EnsureBuiltInUsersAsync(seed);
            var target = await DatabaseSeedHelper.SeedHumanUserAsync(seed, "invalidated-target@example.test");
            id = await new SessionCommands(seed).CreateImpersonation(
                BuiltInEntityIds.SystemUserId, target, ExpiredSession());
        }

        await using (var write = _factory.CreateContext())
        {
            ((IRepository<Session, Guid>)write).Update(id,
                new InvalidSession(Some<User>(new GuestUser(None)), Some(IssuedAt)));
            await write.SaveChangesAsync();
        }

        await using var read = _factory.CreateContext();
        var invalid = Assert.IsType<InvalidSession>((await ((IRepository<Session, Guid>)read).TryFindAsync(id))
            .Match(() => throw new InvalidOperationException(), value => value));
        Assert.Equal(Some(IssuedAt), invalid.InvalidatedAt);
        Assert.IsType<GuestUser>(invalid.InvalidatedBy.Match(
            () => throw new InvalidOperationException(), user => user));
    }
}
