using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Aggregates;
using Behind.Core.Database.Postgres;
using Behind.Core.Domain;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Aggregates;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Postgres;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi;
using Behind.FanSub.WebApi.Endpoints;
using Behind.Tests.Helpers;
using Behind.Web.Database.Postgres;
using Behind.Web.Database.Sqlite;
using Behind.Web.Tools;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using NSubstitute;
using System.Text.Json;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubTeamCatalogPersistenceTests
{
    [Fact]
    public async Task RegistrationValidationRejectsInvalidReviewStateAndUnknownProfile()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new WebContextSqlite(
            new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection).Options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var commands = new FanSubTeamRegistrationCommands(
            context, Substitute.For<IVersionedCommands<FanSubTeamDraft>>(), TimeProvider.System,
            Substitute.For<IModuleNotifications>());
        var draft = new FanSubTeamRegistrationRequestDraft(
            Guid.NewGuid(), 1, Guid.NewGuid(), FanSubTeamRegistrationStatus.Pending, None, None, None);
        var now = DateTimeOffset.UtcNow;
        var invalid = new[]
        {
            draft with { TeamId = Guid.Empty },
            draft with { TeamVersion = 0 },
            draft with { SubmittedBy = Guid.Empty },
            draft with { Status = (FanSubTeamRegistrationStatus)999 },
            draft with { ReviewedBy = Some(Guid.NewGuid()) },
            draft with { ReviewedAt = Some(now) },
            draft with { DecisionNote = Some("note") },
            draft with { Status = FanSubTeamRegistrationStatus.Approved },
            draft with { Status = FanSubTeamRegistrationStatus.Approved, ReviewedBy = Some(Guid.Empty), ReviewedAt = Some(now) },
            draft with { Status = FanSubTeamRegistrationStatus.Approved, ReviewedBy = Some(Guid.NewGuid()) },
            draft with { Status = FanSubTeamRegistrationStatus.Approved, ReviewedBy = Some(Guid.NewGuid()),
                ReviewedAt = Some(now), DecisionNote = Some(new string('x', FanSubTeamRegistrationRequest.MaxDecisionNoteLength + 1)) }
        };
        foreach (var value in invalid)
        {
            var result = Assert.IsType<VersionedSaveResult.Rejected>(await commands.Create(value));
            Assert.Equal(FanSubRejections.InvalidRegistrationRequest, result.Reason);
        }
        var missing = Assert.IsType<VersionedSaveResult.Rejected>(await commands.Create(draft));
        Assert.Equal(FanSubRejections.UnknownTeamProfileVersion, missing.Reason);
    }

    [Fact]
    public async Task RegistrationSubmitRollsBackWhenTeamOrRegistrationFails()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new WebContextSqlite(
            new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection).Options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var teams = Substitute.For<IVersionedCommands<FanSubTeamDraft>>();
        var commands = new FanSubTeamRegistrationCommands(
            context, teams, TimeProvider.System, Substitute.For<IModuleNotifications>());
        var draft = new FanSubTeamDraft("Team", "TEAM", ["Member"], None, "Description", None);
        teams.Create(draft, Arg.Any<CancellationToken>()).Returns(
            new VersionedSaveResult.Rejected("invalid-team"),
            new VersionedSaveResult.VersionConflict(),
            new VersionedSaveResult.Saved(new VersionedKey<Guid>(Guid.NewGuid(), 1)));

        var rejected = Assert.IsType<FanSubTeamRegistrationSubmissionResult.Rejected>(await commands.Submit(draft, Guid.NewGuid()));
        Assert.Equal("invalid-team", rejected.Reason);
        Assert.IsType<FanSubTeamRegistrationSubmissionResult.Conflict>(await commands.Submit(draft, Guid.NewGuid()));
        var unknown = Assert.IsType<FanSubTeamRegistrationSubmissionResult.Rejected>(await commands.Submit(draft, Guid.NewGuid()));
        Assert.Equal(FanSubRejections.UnknownTeamProfileVersion, unknown.Reason);
        Assert.Empty(await context.Set<FanSubTeamRegistrationRequest>().ToListAsync());
    }

    [Fact]
    public async Task RegistrationSubmitRollsBackNotificationFailureOnSqlite()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        await VerifyRegistrationRollback(context);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RegistrationSubmitRollsBackNotificationFailureOnPostgres()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"] ?? throw new InvalidOperationException("Postgres:Image is required.");
        await using var postgres = PostgresTestContainer.Builder(image).WithLabel("behind.test", "fansub-registration-rollback").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<WebContextPostgres>().UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var context = new WebContextPostgres(options, WebToolsModules.Catalog);
        await context.Database.EnsureCreatedAsync();
        await VerifyRegistrationRollback(context);
    }

    private static async Task VerifyRegistrationRollback(AbstractCoreContext database)
    {
        var context = Assert.IsAssignableFrom<IFanSubContext>(database);
        var notifications = Substitute.For<IModuleNotifications>();
        notifications.Raise(Arg.Any<ModuleNotification>(), Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<Guid>(new InvalidOperationException("notification failure")));
        var teams = new FanSubTeamCommands(context, Substitute.For<IModuleFiles>());
        var commands = new FanSubTeamRegistrationCommands(context, teams, TimeProvider.System, notifications);
        var draft = new FanSubTeamDraft("Team", "TEAM", ["Member"], None, "Description", None);

        await using (var transaction = await database.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable))
        {
            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => commands.Submit(draft, Guid.NewGuid()));
            Assert.Equal("notification failure", failure.Message);
            Assert.Empty(await context.FanSubTeams.AsNoTracking().ToListAsync());
            Assert.Empty(await context.FanSubTeamRegistrationRequests.AsNoTracking().ToListAsync());
            Assert.Empty(database.ChangeTracker.Entries<FanSubTeam>());
            Assert.Empty(database.ChangeTracker.Entries<FanSubTeamRegistrationRequest>());
            await transaction.CommitAsync();
        }

        notifications.Raise(Arg.Any<ModuleNotification>(), Arg.Any<CancellationToken>()).Returns(Guid.NewGuid());
        Assert.IsType<FanSubTeamRegistrationSubmissionResult.Submitted>(await commands.Submit(draft, Guid.NewGuid()));
        Assert.Single(await context.FanSubTeams.AsNoTracking().ToListAsync());
        Assert.Single(await context.FanSubTeamRegistrationRequests.AsNoTracking().ToListAsync());
    }

    [Fact]
    public async Task AccountLinkLifecycle_CoversInvalidAndStaleMutations()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var notifications = Substitute.For<IModuleNotifications>();
        var commands = new FanSubTeamMemberAccountLinkCommands(
            context,
            TimeProvider.System,
            notifications);

        Assert.IsType<VersionedSaveResult.NotFound>(await commands.AssignDirect(
            Guid.Empty, 1, 0, Guid.NewGuid(), Guid.NewGuid()));
        Assert.IsType<VersionedSaveResult.NotFound>(await commands.RemoveDirect(
            Guid.Empty, 1, Guid.NewGuid(), 1, Guid.NewGuid()));
        Assert.IsType<VersionedSaveResult.NotFound>(await commands.RequestRemoval(
            Guid.NewGuid(), 1, Guid.NewGuid()));
        Assert.IsType<VersionedSaveResult.NotFound>(await commands.Review(
            Guid.NewGuid(),
            1,
            Guid.NewGuid(),
            FanSubTeamMemberAccountLinkDecision.Approve,
            None));

        Assert.Empty(notifications.ReceivedCalls());
    }

    [Fact]
    public async Task TeamRegistrationAndReleaseSubmission_CoverInvalidAccountGuards()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);

        var registration = new FanSubTeamRegistrationCommands(
            context,
            Substitute.For<IVersionedCommands<FanSubTeamDraft>>(),
            TimeProvider.System,
            Substitute.For<IModuleNotifications>());
        Assert.IsType<FanSubTeamRegistrationSubmissionResult.Rejected>(
            await registration.Submit(
                new FanSubTeamDraft(
                    "Team",
                    "TEAM",
                    ["Member"],
                    None,
                    "Description",
                    None),
                Guid.Empty));

        var submissions = new FanSubReleaseSubmissionCommands(
            context,
            TimeProvider.System,
            Substitute.For<IModuleNotifications>());
        Assert.IsType<VersionedSaveResult.Rejected>(await submissions.Submit(
            Guid.Empty,
            1,
            Guid.Empty,
            Guid.Empty));
        Assert.IsType<VersionedSaveResult.NotFound>(await submissions.Review(
            Guid.NewGuid(),
            1,
            Guid.Empty,
            (FanSubReleaseSubmissionStatus)999,
            None));
    }

    [Fact]
    public async Task TeamQueriesPreserveMemberStatusesAcrossVersions()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        var commands = new FanSubTeamCommands(context, Substitute.For<IModuleFiles>());
        var initial = new FanSubTeamDraft("Status team", "STAT", ["Alice", "Bob"], None, "Description", None);
        var id = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(initial)).Id.Key;
        var queries = new FanSubCatalogQueries(context);
        Assert.Equal(new[] { FanSubTeamMemberStatus.Active, FanSubTeamMemberStatus.Active },
            (await queries.FindPublicTeam(id)).ToNullable()!.MemberStatuses!.Value);

        const string json = """
            {"fullName":"Status team","shortCode":"STAT",
             "members":[{"name":"Alice","status":"Active"},{"name":"Bob","status":"Inactive"}],
             "websiteUrl":null,"description":"Description","logoId":null,"expectedVersion":1}
            """;
        var update = JsonSerializer.Deserialize<UpdateFanSubTeamRequest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        await FanSubTeamEndpoints.Update(id, update, new DefaultHttpContext(), commands);
        var request = new ListRequest(new Flipper(1, 10), None, None);
        var expected = new[] { FanSubTeamMemberStatus.Active, FanSubTeamMemberStatus.Inactive };
        Assert.Equal(expected, (await queries.FindTeam(id)).ToNullable()!.MemberStatuses!.Value);
        Assert.Equal(expected, (await queries.FindPublicTeam(id)).ToNullable()!.MemberStatuses!.Value);
        Assert.Equal(expected, Assert.Single((await queries.ListTeams(request)).Results.GetOrElse([])).MemberStatuses!.Value);
        Assert.Equal(expected, Assert.Single((await queries.ListPublicTeams(request)).Results.GetOrElse([])).MemberStatuses!.Value);
    }

    [Fact]
    public async Task SqliteTeamObservedDeleteRacingVersionedEditRejectsStaleDelete()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = $"fansub-team-lifecycle-race-{Guid.NewGuid():N}",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 1,
            Pooling = false
        }.ToString();
        await using var anchor = new SqliteConnection(connectionString);
        await anchor.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connectionString)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;
        var files = Substitute.For<IModuleFiles>();
        Guid teamId;
        var initial = new FanSubTeamDraft(
            "Lifecycle race", Guid.NewGuid().ToString("N")[..16], [], None, "Original profile", None);
        await using (var seed = new WebContextSqlite(options, WebToolsModules.Catalog))
        {
            TestDbContextFactory.InitializeSchema(seed);
            teamId = Assert.IsType<VersionedSaveResult.Saved>(
                await new FanSubTeamCommands(seed, files).Create(initial)).Id.Key;
        }

        await using var editing = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var deleting = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var editTransaction =
            await editing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.IsType<VersionedSaveResult.Saved>(
            await new FanSubTeamCommands(editing, files).Update(
                teamId, 1, initial with { FullName = "Edited during delete", Description = "Edited profile" }));

        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => new FanSubTeamCommands(deleting, files).DeleteObserved(teamId, 1, 0));
        var sqliteException = exception as SqliteException ?? exception.InnerException as SqliteException;
        Assert.NotNull(sqliteException);
        Assert.Contains(sqliteException.SqliteErrorCode, new[] { 5, 6 });
        await editTransaction.CommitAsync();

        await using var verify = new WebContextSqlite(options, WebToolsModules.Catalog);
        var visible = (await new FanSubCatalogQueries(verify).FindTeam(teamId)).Match(
            () => throw new InvalidOperationException("Team not found."),
            value => value);
        Assert.Equal(2, visible.Version);
        Assert.Equal("Edited during delete", visible.FullName);
        Assert.Equal(
            VersionedLifecycleResult.Conflict,
            await new FanSubTeamCommands(verify, files).DeleteObserved(teamId, 1, 0));
    }

    [Fact]
    public async Task SqliteReleaseObservedDeleteRacingVersionedEditRejectsStaleDelete()
    {
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = $"fansub-release-lifecycle-race-{Guid.NewGuid():N}",
            Mode = SqliteOpenMode.Memory,
            Cache = SqliteCacheMode.Shared,
            DefaultTimeout = 1,
            Pooling = false
        }.ToString();
        await using var anchor = new SqliteConnection(connectionString);
        await anchor.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connectionString)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System))
            .Options;
        var files = Substitute.For<IModuleFiles>();
        var unitId = Guid.NewGuid();
        var draft = new ReleaseDraft(unitId, "en-US", "Original description");
        await using (var seed = new WebContextSqlite(options, WebToolsModules.Catalog))
        {
            TestDbContextFactory.InitializeSchema(seed);
            var property = new IntellectualProperty("Release race property", "");
            var propertyId = Guid.NewGuid();
            seed.Add(property);
            seed.Entry(property).StampVersionedKey(propertyId, 1);
            var work = new Work("Release race work", "", WorkKind.AnimeSeries);
            var workId = Guid.NewGuid();
            seed.Add(work);
            seed.Entry(work).StampVersionedKey(workId, 1);
            seed.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
            var unit = new WorkUnit("Episode", 1);
            seed.Add(unit);
            seed.Entry(unit).StampVersionedKey(unitId, 1);
            seed.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
            await seed.SaveChangesAsync();
        }

        Guid releaseId;
        await using (var seed = new WebContextSqlite(options, WebToolsModules.Catalog))
        {
            releaseId = Assert.IsType<VersionedSaveResult.Saved>(
                await new ReleaseCommands(seed, files, Substitute.For<IModuleNotifications>()).Create(draft)).Id.Key;
        }

        await using var editing = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var deleting = new WebContextSqlite(options, WebToolsModules.Catalog);
        await using var editTransaction =
            await editing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.IsType<VersionedSaveResult.Saved>(
            await new ReleaseCommands(editing, files, Substitute.For<IModuleNotifications>()).Update(
                releaseId, 1, draft with { Description = "Edited during delete" }));

        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => new ReleaseCommands(deleting, files, Substitute.For<IModuleNotifications>()).DeleteObserved(releaseId, 1, 0));
        var sqliteException = exception as SqliteException ?? exception.InnerException as SqliteException;
        Assert.NotNull(sqliteException);
        Assert.Contains(sqliteException.SqliteErrorCode, new[] { 5, 6 });
        await editTransaction.CommitAsync();

        await using var verify = new WebContextSqlite(options, WebToolsModules.Catalog);
        var visible = Assert.Single((await new FanSubCatalogQueries(verify).ListReleases(
            new ListRequest(new Flipper(1, 10), None, None), Some(unitId))).Results.GetOrElse([]));
        Assert.Equal(2, visible.Version);
        Assert.Equal("Edited during delete", visible.Description);
        Assert.Equal(
            VersionedLifecycleResult.Conflict,
            await new ReleaseCommands(verify, files, Substitute.For<IModuleNotifications>()).DeleteObserved(releaseId, 1, 0));
    }

    [Fact]
    public async Task SqliteTeamsAndChoicesRespectPublicVisibility()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection).Options;
        await using var context = new WebContextSqlite(options, WebToolsModules.Catalog);
        TestDbContextFactory.InitializeSchema(context);
        await Exercise(context);
        var auditedOptions = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var audited = new WebContextSqlite(auditedOptions, WebToolsModules.Catalog);
        await ExercisePageKindRules(audited);
        await ExerciseTeamLifecycle(audited);
        await ExerciseReleaseLifecycle(audited);
        await ExerciseOwnerScopedFileCleanup(audited);
        await ExerciseDeliveryVersionCopies(audited);
        await ExerciseReleaseCompletion(audited);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresTeamsAndChoicesRespectPublicVisibility()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = PostgresTestContainer.Builder(image).WithLabel("behind.test", "fansub-teams").Build();
        await postgres.StartAsync();
        var coreOptions = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString()).Options;
        await using (var core = new CoreContextPostgres(coreOptions))
        {
            await core.Database.MigrateAsync();
        }
        var moduleOptions = new DbContextOptionsBuilder<FanSubContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString(),
                provider => provider.MigrationsHistoryTable(FanSubModule.Descriptor.MigrationsHistoryTable))
            .Options;
        await using (var module = new FanSubContextPostgres(moduleOptions))
        {
            await module.Database.MigrateAsync();
        }
        var options = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString()).Options;
        await using var context = new WebContextPostgres(options, WebToolsModules.Catalog);
        await Exercise(context);
        var auditedOptions = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var audited = new WebContextPostgres(auditedOptions, WebToolsModules.Catalog);
        await ExercisePageKindRules(audited);
        await ExerciseTeamLifecycle(audited);
        await ExerciseReleaseLifecycle(audited);
        await ExercisePostgresTeamLifecycleRace(auditedOptions);
        await ExercisePostgresReleaseLifecycleRace(auditedOptions);
        await ExerciseOwnerScopedFileCleanup(audited);
        await ExerciseDeliveryVersionCopies(audited);
        await ExerciseReleaseCompletion(audited);
    }

    private static async Task ExerciseReleaseCompletion(IFanSubContext module)
    {
        var db = module.Context;
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Completion property", "");
        db.Add(property);
        db.Entry(property).StampVersionedKey(propertyId, 1);
        var workId = Guid.NewGuid();
        var work = new Work("Completion series", "", WorkKind.AnimeSeries);
        db.Add(work);
        db.Entry(work).StampVersionedKey(workId, 1);
        db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var unitId = Guid.NewGuid();
        var unit = new WorkUnit("Episode", 1);
        db.Add(unit);
        db.Entry(unit).StampVersionedKey(unitId, 1);
        db.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        var accountId = Guid.NewGuid();

        async Task<(Guid ReleaseId, Guid TeamId)> Draft(int teamCount, int linkedCount, bool delivery = true)
        {
            var releaseId = Guid.NewGuid();
            var release = new Release("en-US", ReleaseStatus.Draft, "");
            db.Add(release);
            db.Entry(release).StampVersionedKey(releaseId, 1);
            db.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;
            var firstTeam = Guid.Empty;
            for (var index = 0; index < teamCount; index++)
            {
                var teamId = Guid.NewGuid();
                if (index == 0) { firstTeam = teamId; }
                var team = new FanSubTeam($"Completion {teamId}", teamId.ToString("N")[..16], ["Member"], "");
                db.Add(team);
                db.Entry(team).StampVersionedKey(teamId, 1);
                var participant = new ReleaseTeamMembership();
                db.Add(participant);
                db.Entry(participant).StampVersionedKey(Guid.NewGuid(), 1);
                db.Entry(participant).Property<Guid>("ReleaseId").CurrentValue = releaseId;
                db.Entry(participant).Property<long>("ReleaseVersion").CurrentValue = 1;
                db.Entry(participant).Property<Guid>("TeamId").CurrentValue = teamId;
                db.Entry(participant).Property<long>("TeamVersion").CurrentValue = 1;
                if (index < linkedCount)
                {
                    var link = new FanSubTeamMemberAccountLink(accountId, FanSubTeamMemberAccountLinkStatus.Approved);
                    db.Add(link);
                    db.Entry(link).StampVersionedKey(Guid.NewGuid(), 1);
                    db.Entry(link).Property<Guid>("TeamId").CurrentValue = teamId;
                    db.Entry(link).Property<long>("TeamVersion").CurrentValue = 1;
                    db.Entry(link).Property<int>("MemberIndex").CurrentValue = 0;
                    db.Entry(link).Property<Guid>("AccountId").CurrentValue = accountId;
                }
            }
            if (delivery)
            {
                var item = new ReleaseDeliveryItem(ReleaseDeliveryKind.WebLink, "Subtitles", null,
                    "https://example.org/subtitles.srt");
                db.Add(item);
                db.Entry(item).StampVersionedKey(Guid.NewGuid(), 1);
                db.Entry(item).Property<Guid>("ReleaseId").CurrentValue = releaseId;
                db.Entry(item).Property<long>("ReleaseVersion").CurrentValue = 1;
            }
            await db.SaveChangesAsync();
            return (releaseId, firstTeam);
        }

        var completion = new FanSubReleaseCompletionCommands(module,
            new FanSubReleaseSubmissionCommands(module, TimeProvider.System, Substitute.For<IModuleNotifications>()),
            new ReleaseCommands(module, Substitute.For<IModuleFiles>(), Substitute.For<IModuleNotifications>()));
        var eligible = await Draft(2, 1);
        Assert.True(await completion.CanPublishImmediately(
            eligible.ReleaseId, 1, accountId, true));
        var result = await completion.Complete(eligible.ReleaseId, 1, eligible.TeamId, accountId, true, 1024, 1024);
        Assert.True(result.Published);
        Assert.IsType<VersionedSaveResult.Saved>(result.Result);
        Assert.True(await module.Releases.AnyAsync(row =>
            EF.Property<Guid>(row, VersionedColumns.Key) == eligible.ReleaseId
            && EF.Property<long>(row, VersionedColumns.Version) == 2 && row.Status == ReleaseStatus.Published));
        Assert.True(await module.FanSubReleaseSubmissions.AnyAsync(row =>
            EF.Property<Guid>(row, "ReleaseId") == eligible.ReleaseId
            && row.Status == FanSubReleaseSubmissionStatus.Approved
            && EF.Property<Guid?>(row, "ReviewedBy") == accountId));

        var noGrant = await Draft(1, 1);
        result = await completion.Complete(noGrant.ReleaseId, 1, noGrant.TeamId, accountId, false, 1024, 1024);
        Assert.False(result.Published);
        Assert.IsType<VersionedSaveResult.Saved>(result.Result);
        Assert.True(await module.FanSubReleaseSubmissions.AnyAsync(row =>
            EF.Property<Guid>(row, "ReleaseId") == noGrant.ReleaseId
            && row.Status == FanSubReleaseSubmissionStatus.Pending));

        var denied = await completion.PublishSubmitted(noGrant.ReleaseId, 1, accountId, false, 1024, 1024);
        Assert.Equal(FanSubRejections.ReleaseSubmissionNotApproved,
            Assert.IsType<VersionedSaveResult.Rejected>(denied).Reason);
        var publishedPending = await completion.PublishSubmitted(noGrant.ReleaseId, 1, accountId, true, 1024, 1024);
        Assert.IsType<VersionedSaveResult.Saved>(publishedPending);
        Assert.True(await module.FanSubReleaseSubmissions.AnyAsync(row =>
            EF.Property<Guid>(row, "ReleaseId") == noGrant.ReleaseId
            && row.Status == FanSubReleaseSubmissionStatus.Approved
            && EF.Property<Guid?>(row, "ReviewedBy") == accountId));

        var submissions = new FanSubReleaseSubmissionCommands(module, TimeProvider.System, Substitute.For<IModuleNotifications>());
        var previouslyApproved = await Draft(1, 0);
        var approvedSubmission = Assert.IsType<VersionedSaveResult.Saved>(await submissions.Submit(
            previouslyApproved.ReleaseId, 1, previouslyApproved.TeamId, accountId));
        Assert.IsType<VersionedSaveResult.Saved>(await submissions.Review(
            approvedSubmission.Id.Key, approvedSubmission.Id.Version, accountId,
            FanSubReleaseSubmissionStatus.Approved, None));
        Assert.IsType<VersionedSaveResult.Saved>(await completion.PublishSubmitted(
            previouslyApproved.ReleaseId, 1, accountId, false, 1024, 1024));

        var rejectedDraft = await Draft(1, 1);
        var rejectedSubmission = Assert.IsType<VersionedSaveResult.Saved>(await submissions.Submit(
            rejectedDraft.ReleaseId, 1, rejectedDraft.TeamId, accountId));
        Assert.IsType<VersionedSaveResult.Saved>(await submissions.Review(
            rejectedSubmission.Id.Key, rejectedSubmission.Id.Version, accountId,
            FanSubReleaseSubmissionStatus.Rejected, None));
        denied = await completion.PublishSubmitted(rejectedDraft.ReleaseId, 1, accountId, true, 1024, 1024);
        Assert.Equal(FanSubRejections.ReleaseSubmissionNotApproved,
            Assert.IsType<VersionedSaveResult.Rejected>(denied).Reason);

        var missingTeam = await Draft(21, 0);
        result = await completion.Complete(missingTeam.ReleaseId, 1, missingTeam.TeamId, accountId, true, 1024, 1024);
        Assert.False(result.Published);
        Assert.IsType<VersionedSaveResult.Saved>(result.Result);
        Assert.True(await module.FanSubReleaseSubmissions.AnyAsync(row =>
            EF.Property<Guid>(row, "ReleaseId") == missingTeam.ReleaseId
            && row.Status == FanSubReleaseSubmissionStatus.Pending));
        denied = await completion.PublishSubmitted(missingTeam.ReleaseId, 1, accountId, true, 1024, 1024);
        Assert.Equal(FanSubRejections.ReleaseSubmissionNotApproved,
            Assert.IsType<VersionedSaveResult.Rejected>(denied).Reason);

        var failedPublication = await Draft(1, 1, false);
        result = await completion.Complete(
            failedPublication.ReleaseId, 1, failedPublication.TeamId, accountId, false, 1024, 1024);
        Assert.IsType<VersionedSaveResult.Saved>(result.Result);
        var failed = await completion.PublishSubmitted(failedPublication.ReleaseId, 1, accountId, true, 1024, 1024);
        Assert.Equal(FanSubRejections.ReleaseDeliveryRequired,
            Assert.IsType<VersionedSaveResult.Rejected>(failed).Reason);
        db.ChangeTracker.Clear();
        Assert.False(await module.FanSubReleaseSubmissions.AnyAsync(row =>
            EF.Property<Guid>(row, "ReleaseId") == failedPublication.ReleaseId
            && row.Status == FanSubReleaseSubmissionStatus.Approved));
        Assert.True(await module.FanSubReleaseSubmissions.AnyAsync(row =>
            EF.Property<Guid>(row, "ReleaseId") == failedPublication.ReleaseId
            && row.Status == FanSubReleaseSubmissionStatus.Pending));

        async Task Profile(Guid teamId, long version, params string[] members)
        {
            var profile = new FanSubTeam("Updated team", teamId.ToString("N")[..16], [.. members], "");
            db.Add(profile);
            db.Entry(profile).StampVersionedKey(teamId, version);
            await db.SaveChangesAsync();
        }

        async Task ProfileWithStatus(
            Guid teamId,
            long version,
            string member,
            FanSubTeamMemberStatus status)
        {
            var profile = new FanSubTeam(
                "Updated team", teamId.ToString("N")[..16], [member], "", [status]);
            db.Add(profile);
            db.Entry(profile).StampVersionedKey(teamId, version);
            await db.SaveChangesAsync();
        }

        async Task AssignWork(Guid teamId)
        {
            var assignment = new WorkTeamAssignment();
            db.Add(assignment);
            db.Entry(assignment).StampVersionedKey(Guid.NewGuid(), 1);
            db.Entry(assignment).Property<Guid>("WorkId").CurrentValue = workId;
            db.Entry(assignment).Property<Guid>("TeamId").CurrentValue = teamId;
            await db.SaveChangesAsync();
        }

        var accountLinks = new FanSubTeamMemberAccountLinkQueries(module);
        var updatedTeam = await Draft(1, 1);
        await Profile(updatedTeam.TeamId, 2, "Another member", "Member");
        await Profile(updatedTeam.TeamId, 3, "Member", "Another member");
        Assert.True(await accountLinks.IsWorkUploaderAccountAllowed(workId, updatedTeam.TeamId, 1, accountId));
        Assert.False(await accountLinks.IsWorkUploaderAccountAllowed(workId, updatedTeam.TeamId, 1, Guid.NewGuid()));
        await AssignWork(updatedTeam.TeamId);
        Assert.True(await accountLinks.IsWorkUploaderAccountAllowed(workId, updatedTeam.TeamId, 1, accountId));
        Assert.False(await accountLinks.IsWorkUploaderAccountAllowed(workId, updatedTeam.TeamId, 1, Guid.NewGuid()));
        Assert.True(await completion.CanPublishImmediately(updatedTeam.ReleaseId, 1, accountId, true));
        Assert.False(await completion.CanPublishImmediately(updatedTeam.ReleaseId, 1, accountId, false));
        result = await completion.Complete(
            updatedTeam.ReleaseId, 1, updatedTeam.TeamId, accountId, true, 1024, 1024);
        Assert.True(result.Published);
        Assert.IsType<VersionedSaveResult.Saved>(result.Result);

        var pendingUpdatedTeam = await Draft(1, 1);
        var pendingUpdated = await submissions.Submit(
            pendingUpdatedTeam.ReleaseId, 1, pendingUpdatedTeam.TeamId, accountId);
        Assert.IsType<VersionedSaveResult.Saved>(pendingUpdated);
        await Profile(pendingUpdatedTeam.TeamId, 2, "Member", "Another member");
        Assert.IsType<VersionedSaveResult.Saved>(await completion.PublishSubmitted(
            pendingUpdatedTeam.ReleaseId, 1, accountId, true, 1024, 1024));

        var formerMember = await Draft(1, 1);
        await Profile(formerMember.TeamId, 2, "Another member");
        await Profile(formerMember.TeamId, 3, "Member");
        await AssignWork(formerMember.TeamId);
        Assert.False(await accountLinks.IsWorkUploaderAccountAllowed(workId, formerMember.TeamId, 1, accountId));
        result = await completion.Complete(
            formerMember.ReleaseId, 1, formerMember.TeamId, accountId, true, 1024, 1024);
        Assert.False(result.Published);
        Assert.IsType<VersionedSaveResult.Saved>(result.Result);

        var caseRenamedInactiveMember = await Draft(1, 1);
        await AssignWork(caseRenamedInactiveMember.TeamId);
        await ProfileWithStatus(
            caseRenamedInactiveMember.TeamId, 2, "member", FanSubTeamMemberStatus.Inactive);
        Assert.False(await accountLinks.IsWorkUploaderAccountAllowed(
            workId, caseRenamedInactiveMember.TeamId, 1, accountId));
        Assert.False(await completion.CanPublishImmediately(
            caseRenamedInactiveMember.ReleaseId, 1, accountId, true));
        await ProfileWithStatus(
            caseRenamedInactiveMember.TeamId, 3, "MEMBER", FanSubTeamMemberStatus.Active);
        Assert.False(await accountLinks.IsWorkUploaderAccountAllowed(
            workId, caseRenamedInactiveMember.TeamId, 1, accountId));
        Assert.False(await completion.CanPublishImmediately(
            caseRenamedInactiveMember.ReleaseId, 1, accountId, true));

        var reassignedMember = await Draft(1, 1);
        await Profile(reassignedMember.TeamId, 2, "Member");
        var replacementAccount = Guid.NewGuid();
        var replacementLink = new FanSubTeamMemberAccountLink(
            replacementAccount, FanSubTeamMemberAccountLinkStatus.Approved);
        db.Add(replacementLink);
        var replacementLinkId = Guid.NewGuid();
        db.Entry(replacementLink).StampVersionedKey(replacementLinkId, 1);
        db.Entry(replacementLink).Property<Guid>("TeamId").CurrentValue = reassignedMember.TeamId;
        db.Entry(replacementLink).Property<long>("TeamVersion").CurrentValue = 2;
        db.Entry(replacementLink).Property<int>("MemberIndex").CurrentValue = 0;
        db.Entry(replacementLink).Property<Guid>("AccountId").CurrentValue = replacementAccount;
        await db.SaveChangesAsync();
        await AssignWork(reassignedMember.TeamId);
        Assert.False(await accountLinks.IsWorkUploaderAccountAllowed(workId, reassignedMember.TeamId, 1, accountId));
        Assert.True(await accountLinks.IsWorkUploaderAccountAllowed(workId, reassignedMember.TeamId, 1, replacementAccount));
        Assert.False(await completion.CanPublishImmediately(reassignedMember.ReleaseId, 1, accountId, true));
        var removedReplacement = new FanSubTeamMemberAccountLink(
            replacementAccount, FanSubTeamMemberAccountLinkStatus.Removed);
        db.Add(removedReplacement);
        db.Entry(removedReplacement).StampVersionedKey(replacementLinkId, 2);
        db.Entry(removedReplacement).Property<Guid>("TeamId").CurrentValue = reassignedMember.TeamId;
        db.Entry(removedReplacement).Property<long>("TeamVersion").CurrentValue = 2;
        db.Entry(removedReplacement).Property<int>("MemberIndex").CurrentValue = 0;
        db.Entry(removedReplacement).Property<Guid>("AccountId").CurrentValue = replacementAccount;
        await db.SaveChangesAsync();
        Assert.False(await accountLinks.IsWorkUploaderAccountAllowed(workId, reassignedMember.TeamId, 1, accountId));
        Assert.False(await accountLinks.IsWorkUploaderAccountAllowed(workId, reassignedMember.TeamId, 1, replacementAccount));
        Assert.False(await completion.CanPublishImmediately(reassignedMember.ReleaseId, 1, accountId, true));

        var revokedNewerLink = await Draft(1, 1);
        await Profile(revokedNewerLink.TeamId, 2, "Member");
        var revoked = new FanSubTeamMemberAccountLink(accountId, FanSubTeamMemberAccountLinkStatus.Removed);
        db.Add(revoked);
        db.Entry(revoked).StampVersionedKey(Guid.NewGuid(), 1);
        db.Entry(revoked).Property<Guid>("TeamId").CurrentValue = revokedNewerLink.TeamId;
        db.Entry(revoked).Property<long>("TeamVersion").CurrentValue = 2;
        db.Entry(revoked).Property<int>("MemberIndex").CurrentValue = 0;
        db.Entry(revoked).Property<Guid>("AccountId").CurrentValue = accountId;
        var unassignedWorkId = Guid.NewGuid();
        var unassignedWork = new Work("Unassigned", "", WorkKind.AnimeSeries);
        db.Add(unassignedWork);
        db.Entry(unassignedWork).StampVersionedKey(unassignedWorkId, 1);
        db.Entry(unassignedWork).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        await db.SaveChangesAsync();
        Assert.False(await accountLinks.IsWorkUploaderAccountAllowed(
            unassignedWorkId, revokedNewerLink.TeamId, 1, accountId));
        await AssignWork(revokedNewerLink.TeamId);
        Assert.False(await accountLinks.IsWorkUploaderAccountAllowed(workId, revokedNewerLink.TeamId, 1, accountId));
        Assert.False(await completion.CanPublishImmediately(revokedNewerLink.ReleaseId, 1, accountId, true));

        var removedMember = await Draft(1, 1);
        var linkId = await module.FanSubTeamMemberAccountLinks
            .Where(link => EF.Property<Guid>(link, "TeamId") == removedMember.TeamId)
            .Select(link => EF.Property<Guid>(link, VersionedColumns.Key)).SingleAsync();
        var removedLink = new FanSubTeamMemberAccountLink(accountId, FanSubTeamMemberAccountLinkStatus.Removed);
        db.Add(removedLink);
        db.Entry(removedLink).StampVersionedKey(linkId, 2);
        db.Entry(removedLink).Property<Guid>("TeamId").CurrentValue = removedMember.TeamId;
        db.Entry(removedLink).Property<long>("TeamVersion").CurrentValue = 1;
        db.Entry(removedLink).Property<int>("MemberIndex").CurrentValue = 0;
        db.Entry(removedLink).Property<Guid>("AccountId").CurrentValue = accountId;
        await db.SaveChangesAsync();
        await AssignWork(removedMember.TeamId);
        Assert.False(await accountLinks.IsWorkUploaderAccountAllowed(workId, removedMember.TeamId, 1, accountId));
        result = await completion.Complete(
            removedMember.ReleaseId, 1, removedMember.TeamId, accountId, true, 1024, 1024);
        Assert.False(result.Published);
        Assert.IsType<VersionedSaveResult.Saved>(result.Result);

        var stale = await Draft(1, 1);
        result = await completion.Complete(stale.ReleaseId, 2, stale.TeamId, accountId, true, 1024, 1024);
        Assert.False(result.Published);
        Assert.IsNotType<VersionedSaveResult.Saved>(result.Result);

        var empty = await Draft(1, 1, false);
        result = await completion.Complete(empty.ReleaseId, 1, empty.TeamId, accountId, true, 1024, 1024);
        Assert.False(result.Published);
        Assert.Equal(FanSubRejections.ReleaseDeliveryRequired,
            Assert.IsType<VersionedSaveResult.Rejected>(result.Result).Reason);
        db.ChangeTracker.Clear();
        Assert.False(await module.FanSubReleaseSubmissions.AnyAsync(row =>
            EF.Property<Guid>(row, "ReleaseId") == empty.ReleaseId));
    }

    private static async Task ExercisePageKindRules(IFanSubContext module)
    {
        var db = module.Context;
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Page formats", "");
        db.Add(property);
        db.Entry(property).StampVersionedKey(propertyId, 1);
        var files = Substitute.For<IModuleFiles>();
        var imageId = Guid.NewGuid();
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>()).Returns(imageId);
        files.GetScoped(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Some(new IModuleFiles.FileMetadata(
                call.ArgAt<Guid>(2), 1, "page.png", "image/png", 1)));
        var accountLinks = Substitute.For<IFanSubTeamMemberAccountLinkQueries>();
        var pageCommands = new ReleasePageCommands(module, files, accountLinks);
        var cases = new Dictionary<WorkKind, (Guid Work, Guid Unit, Guid Release)>();
        foreach (var kind in Enum.GetValues<WorkKind>())
        {
            var workId = Guid.NewGuid();
            var unitId = Guid.NewGuid();
            var releaseId = Guid.NewGuid();
            cases.Add(kind, (workId, unitId, releaseId));
            var work = new Work(kind.ToString(), "", kind);
            db.Add(work);
            db.Entry(work).StampVersionedKey(workId, 1);
            db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
            var unit = new WorkUnit("Part", 1);
            db.Add(unit);
            db.Entry(unit).StampVersionedKey(unitId, 1);
            db.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
            var release = new Release("en-US", ReleaseStatus.Draft, "");
            db.Add(release);
            db.Entry(release).StampVersionedKey(releaseId, 1);
            db.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;
        }
        var manga = cases[WorkKind.Manga];
        var teamId = Guid.NewGuid();
        var team = new FanSubTeam("Page upload team", "PAGEUPLOAD", ["Page member"], "");
        db.Add(team);
        db.Entry(team).StampVersionedKey(teamId, 1);
        var updatedTeam = new FanSubTeam("Updated page upload team", "PAGEUPLOAD", ["Page member"], "");
        db.Add(updatedTeam);
        db.Entry(updatedTeam).StampVersionedKey(teamId, 2);
        var membership = new ReleaseTeamMembership();
        db.Add(membership);
        db.Entry(membership).StampVersionedKey(Guid.NewGuid(), 1);
        db.Entry(membership).Property<Guid>("ReleaseId").CurrentValue = manga.Release;
        db.Entry(membership).Property<long>("ReleaseVersion").CurrentValue = 1;
        db.Entry(membership).Property<Guid>("TeamId").CurrentValue = teamId;
        db.Entry(membership).Property<long>("TeamVersion").CurrentValue = 1;
        var accountId = Guid.NewGuid();
        var linkId = Guid.NewGuid();
        var link = new FanSubTeamMemberAccountLink(accountId, FanSubTeamMemberAccountLinkStatus.Approved);
        db.Add(link);
        db.Entry(link).StampVersionedKey(linkId, 1);
        db.Entry(link).Property<Guid>("TeamId").CurrentValue = teamId;
        db.Entry(link).Property<long>("TeamVersion").CurrentValue = 1;
        db.Entry(link).Property<int>("MemberIndex").CurrentValue = 0;
        db.Entry(link).Property<Guid>("AccountId").CurrentValue = accountId;
        var assignment = new WorkTeamAssignment();
        db.Add(assignment);
        db.Entry(assignment).StampVersionedKey(Guid.NewGuid(), 1);
        db.Entry(assignment).Property<Guid>("WorkId").CurrentValue = manga.Work;
        db.Entry(assignment).Property<Guid>("TeamId").CurrentValue = teamId;
        accountLinks.IsWorkUploaderAccountAllowed(
                manga.Work, teamId, 1, accountId, Arg.Any<CancellationToken>())
            .Returns(true);
        await db.SaveChangesAsync();

        foreach (var (kind, ids) in cases)
        {
            var result = await pageCommands.Create(new ReleasePageDraft(ids.Release, 1, Guid.NewGuid(), "page.png", 0));
            if (kind is WorkKind.Manga or WorkKind.VisualNovel)
            {
                Assert.IsType<VersionedSaveResult.Saved>(result);
            }
            else
            {
                Assert.Equal(FanSubRejections.ReleasePagesNotSupported,
                    Assert.IsType<VersionedSaveResult.Rejected>(result).Reason);
                var upload = await pageCommands.Upload(ids.Release, 1, Guid.NewGuid(), Guid.NewGuid(),
                    "page.png", TestImages.Png(2, 2), 100_000, 100, CancellationToken.None);
                Assert.Equal(FanSubRejections.ReleasePagesNotSupported,
                    Assert.IsType<VersionedSaveResult.Rejected>(
                        Assert.IsType<ReleasePageUploadResult.Failed>(upload).Result).Reason);
            }
        }

        var anime = cases[WorkKind.AnimeSeries];
        var workResult = await new WorkCommands(module, files)
            .Update(manga.Work, 1, new WorkDraft("Manga", "", WorkKind.AnimeSeries, propertyId));
        Assert.Equal(FanSubRejections.WorkHasReleasePages,
            Assert.IsType<VersionedSaveResult.Rejected>(workResult).Reason);
        var unitResult = await new WorkUnitCommands(module, Substitute.For<IModuleFiles>())
            .Update(manga.Unit, 1, new WorkUnitDraft("Part", 2, anime.Work));
        Assert.Equal(FanSubRejections.WorkHasReleasePages,
            Assert.IsType<VersionedSaveResult.Rejected>(unitResult).Reason);
        var releaseResult = await new ReleaseCommands(module, files, Substitute.For<IModuleNotifications>())
            .Update(manga.Release, 1, new ReleaseDraft(anime.Unit, "hu-HU", ""));
        Assert.Equal(FanSubRejections.WorkHasReleasePages,
            Assert.IsType<VersionedSaveResult.Rejected>(releaseResult).Reason);

        var catalog = new FanSubCatalogQueries(module);
        foreach (var (kind, ids) in cases)
        {
            var listing = (await catalog.FindRelease(ids.Release)).Match(
                () => throw new InvalidOperationException("Release not found."), value => value);
            Assert.Equal(kind, listing.WorkKind);
        }

        var pageQueries = new FanSubReleasePageQueries(module);
        var activePage = Assert.Single((await pageQueries.ListDraft(manga.Release, 1)).GetOrElse([]));
        Assert.Equal(0, activePage.LifecycleToken);
        Assert.IsType<VersionedSaveResult.Saved>(await pageCommands.DeleteDraftPageObserved(
                manga.Release, 1, activePage.Id, activePage.Version, activePage.LifecycleToken));
        var deletedPage = Assert.Single((await pageQueries.ListDraft(
                manga.Release, 1, state: DeletionState.Deleted)).GetOrElse([]));
        Assert.Equal(1, deletedPage.LifecycleToken);
        Assert.IsType<VersionedSaveResult.Saved>(await pageCommands.RestoreDraftPageObserved(
                manga.Release, 1, deletedPage.Id, deletedPage.Version, deletedPage.LifecycleToken));
        var restoredPage = Assert.Single((await pageQueries.ListDraft(manga.Release, 1)).GetOrElse([]));
        Assert.Equal(2, restoredPage.LifecycleToken);
        Assert.IsType<VersionedSaveResult.Saved>(await pageCommands.DeleteDraftPageObserved(
                manga.Release, 1, restoredPage.Id, restoredPage.Version, restoredPage.LifecycleToken));
        var deletedAgain = Assert.Single((await pageQueries.ListDraft(
                manga.Release, 1, state: DeletionState.Deleted)).GetOrElse([]));
        Assert.Equal(3, deletedAgain.LifecycleToken);
        Assert.IsType<VersionedSaveResult.VersionConflict>(await pageCommands.RestoreDraftPageObserved(
                manga.Release, 1, deletedAgain.Id, deletedAgain.Version, deletedPage.LifecycleToken));

        var authenticatedPages = new ReleasePageCommands(
            module, files, new FanSubTeamMemberAccountLinkQueries(module));
        Assert.IsType<ReleasePageUploadResult.Saved>(await authenticatedPages.Upload(
            manga.Release, 1, teamId, accountId, "retained-member.png",
            TestImages.Png(2, 2), 100_000, 100));
        Assert.IsType<VersionedSaveResult.Saved>(
            await new FanSubTeamMemberAccountLinkCommands(module, TimeProvider.System, Substitute.For<IModuleNotifications>())
                .RemoveDirect(teamId, 2, linkId, 1, accountId));
        Assert.IsType<VersionedSaveResult.NotFound>(
            Assert.IsType<ReleasePageUploadResult.Failed>(await authenticatedPages.Upload(
                manga.Release, 1, teamId, accountId, "revoked-member.png",
                TestImages.Png(2, 2), 100_000, 100)).Result);

        files.Attach(
                FanSubFileTypes.ReleasePages,
                manga.Release,
                Arg.Any<IReadOnlyCollection<Guid>>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new IOException("Page storage is unavailable.")));
        await Assert.ThrowsAsync<IOException>(() => pageCommands.Upload(
            manga.Release,
            1,
            teamId,
            accountId,
            "upload-failure.png",
            TestImages.Png(2, 2),
            100_000,
            100));
        await files.Received(1).DeleteScopedFile(
            FanSubFileTypes.ReleasePages,
            manga.Release,
            imageId,
            Arg.Any<CancellationToken>());
    }

    private static async Task ExerciseDeliveryVersionCopies(IFanSubContext module)
    {
        var db = module.Context;
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Delivery property", "");
        db.Add(property);
        db.Entry(property).StampVersionedKey(propertyId, 1);
        var workId = Guid.NewGuid();
        var work = new Work("Delivery series", "", WorkKind.AnimeSeries);
        db.Add(work);
        db.Entry(work).StampVersionedKey(workId, 1);
        db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var unitId = Guid.NewGuid();
        var unit = new WorkUnit("Episode", 1);
        db.Add(unit);
        db.Entry(unit).StampVersionedKey(unitId, 1);
        db.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        var releaseId = Guid.NewGuid();
        var release = new Release("en-US", ReleaseStatus.Draft, "");
        db.Add(release);
        db.Entry(release).StampVersionedKey(releaseId, 1);
        db.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;
        var teamId = Guid.NewGuid();
        var team = new FanSubTeam("Delivery team", "DELIVERY", [], "");
        db.Add(team);
        db.Entry(team).StampVersionedKey(teamId, 1);
        var membership = new ReleaseTeamMembership();
        db.Add(membership);
        db.Entry(membership).StampVersionedKey(Guid.NewGuid(), 1);
        db.Entry(membership).Property<Guid>("ReleaseId").CurrentValue = releaseId;
        db.Entry(membership).Property<long>("ReleaseVersion").CurrentValue = 1;
        db.Entry(membership).Property<Guid>("TeamId").CurrentValue = teamId;
        db.Entry(membership).Property<long>("TeamVersion").CurrentValue = 1;
        await db.SaveChangesAsync();

        var emptyReleaseId = Guid.NewGuid();
        var emptyRelease = new Release("hu-HU", ReleaseStatus.Draft, "");
        db.Add(emptyRelease);
        db.Entry(emptyRelease).StampVersionedKey(emptyReleaseId, 1);
        db.Entry(emptyRelease).Property<Guid>("WorkUnitId").CurrentValue = unitId;
        var emptyMembership = new ReleaseTeamMembership();
        db.Add(emptyMembership);
        db.Entry(emptyMembership).StampVersionedKey(Guid.NewGuid(), 1);
        db.Entry(emptyMembership).Property<Guid>("ReleaseId").CurrentValue = emptyReleaseId;
        db.Entry(emptyMembership).Property<long>("ReleaseVersion").CurrentValue = 1;
        db.Entry(emptyMembership).Property<Guid>("TeamId").CurrentValue = teamId;
        db.Entry(emptyMembership).Property<long>("TeamVersion").CurrentValue = 1;
        await db.SaveChangesAsync();
        var emptySubmissionCommands = new FanSubReleaseSubmissionCommands(module, TimeProvider.System, Substitute.For<IModuleNotifications>());
        var emptySubmission = Assert.IsType<VersionedSaveResult.Saved>(await emptySubmissionCommands.Submit(
            emptyReleaseId, 1, teamId, Guid.NewGuid()));
        Assert.IsType<VersionedSaveResult.Saved>(await emptySubmissionCommands.Review(
            emptySubmission.Id.Key, 1, Guid.NewGuid(), FanSubReleaseSubmissionStatus.Approved, None));
        var emptyPublish = await new ReleaseCommands(module, Substitute.For<IModuleFiles>(), Substitute.For<IModuleNotifications>())
            .Publish(emptyReleaseId, 1, 1024, 1024);
        Assert.Equal(FanSubRejections.ReleaseDeliveryRequired,
            Assert.IsType<VersionedSaveResult.Rejected>(emptyPublish).Reason);

        var fileId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var files = Substitute.For<IModuleFiles>();
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>()).Returns(fileId);
        files.GetScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileMetadata(fileId, 1, "subtitles.srt", "application/octet-stream", 4)));
        files.OpenScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, 1024, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileContent("application/octet-stream", "text"u8.ToArray())));
        var accounts = Substitute.For<IFanSubTeamMemberAccountLinkQueries>();
        accounts.IsWorkUploaderAccountAllowed(workId, teamId, 1, accountId, Arg.Any<CancellationToken>())
            .Returns(true);
        var delivery = new ReleaseDeliveryCommands(module, files, accounts);
        var failedFileId = Guid.NewGuid();
        var failingFiles = Substitute.For<IModuleFiles>();
        failingFiles.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>())
            .Returns(failedFileId);
        failingFiles.Attach(
                FanSubFileTypes.ReleaseDeliveryFiles,
                releaseId,
                Arg.Any<IReadOnlyCollection<Guid>>(),
                Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException(new IOException("Delivery storage is unavailable.")));
        var failingDelivery = new ReleaseDeliveryCommands(module, failingFiles, accounts);
        await Assert.ThrowsAsync<IOException>(() => failingDelivery.AddFile(
            releaseId,
            1,
            teamId,
            accountId,
            "upload-failure.srt",
            "text"u8.ToArray(),
            1024));
        await failingFiles.Received(1).DeleteScopedFile(
            FanSubFileTypes.ReleaseDeliveryFiles,
            releaseId,
            failedFileId,
            Arg.Any<CancellationToken>());

        var missingScopedFileId = Guid.NewGuid();
        var missingScopeFiles = Substitute.For<IModuleFiles>();
        missingScopeFiles.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>())
            .Returns(missingScopedFileId);
        missingScopeFiles.Attach(
                FanSubFileTypes.ReleaseDeliveryFiles,
                releaseId,
                Arg.Any<IReadOnlyCollection<Guid>>(),
                Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        missingScopeFiles.GetScoped(
                FanSubFileTypes.ReleaseDeliveryFiles,
                releaseId,
                missingScopedFileId,
                Arg.Any<CancellationToken>())
            .Returns(None);
        missingScopeFiles.DeleteScopedFile(
                FanSubFileTypes.ReleaseDeliveryFiles,
                releaseId,
                missingScopedFileId,
                Arg.Any<CancellationToken>())
            .Returns(true);
        var missingScopeDelivery = new ReleaseDeliveryCommands(module, missingScopeFiles, accounts);
        await Assert.ThrowsAsync<InvalidOperationException>(() => missingScopeDelivery.AddFile(
            releaseId,
            1,
            teamId,
            accountId,
            "missing-scope.srt",
            "text"u8.ToArray(),
            1024));
        await missingScopeFiles.Received(1).DeleteScopedFile(
            FanSubFileTypes.ReleaseDeliveryFiles,
            releaseId,
            missingScopedFileId,
            Arg.Any<CancellationToken>());

        var emptyIdFiles = Substitute.For<IModuleFiles>();
        emptyIdFiles.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>()).Returns(Guid.Empty);
        var emptyIdDelivery = new ReleaseDeliveryCommands(module, emptyIdFiles, accounts);
        await Assert.ThrowsAsync<InvalidOperationException>(() => emptyIdDelivery.AddFile(
            releaseId, 1, teamId, accountId, "empty-id.srt", "text"u8.ToArray(), 1024));
        await emptyIdFiles.DidNotReceiveWithAnyArgs().Attach(default!, default, default!, default);
        await emptyIdFiles.Received(1).DeleteScopedFile(
            FanSubFileTypes.ReleaseDeliveryFiles, releaseId, Guid.Empty, CancellationToken.None);

        var magnet = "magnet:?xt=urn:btih:example";
        var sourceFile = Assert.IsType<VersionedSaveResult.Saved>(await delivery.AddFile(
            releaseId, 1, teamId, accountId, "subtitles.srt", "text"u8.ToArray(), 1024));
        Assert.IsType<VersionedSaveResult.Saved>(await delivery.Delete(releaseId, 1, sourceFile.Id.Key, 1));
        var fileLifecycleToken = await module.LifecycleTokenAsync(
            nameof(ReleaseDeliveryItem), $"{sourceFile.Id.Key}:1", CancellationToken.None);
        files.GetScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, Arg.Any<CancellationToken>())
            .Returns(None);
        Assert.Equal(FanSubRejections.InvalidReleaseDelivery,
            Assert.IsType<VersionedSaveResult.Rejected>(
                await delivery.RestoreObserved(releaseId, 1, sourceFile.Id.Key, 1, fileLifecycleToken)).Reason);
        files.GetScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileMetadata(fileId, 1, "subtitles.srt", "application/octet-stream", 4)));
        Assert.IsType<VersionedSaveResult.Saved>(
            await delivery.RestoreObserved(releaseId, 1, sourceFile.Id.Key, 1, fileLifecycleToken));
        Assert.IsType<VersionedSaveResult.Saved>(await delivery.AddLink(
            releaseId, 1, teamId, accountId, "Magnet", magnet));
        var ageRestriction = new ContentRestriction(nameof(ReleaseDeliveryItem), 18);
        db.Add(ageRestriction);
        db.Entry(ageRestriction).StampVersionedKey(Guid.NewGuid(), 1);
        db.Entry(ageRestriction).Property<Guid>(ContentRestrictionConfiguration.EntityIdProperty).CurrentValue = sourceFile.Id.Key;
        var localeStore = (IContentLocaleStore)module;
        await localeStore.StageContentLocale(nameof(ReleaseDeliveryItem), sourceFile.Id.Key, Some("hu-HU"), CancellationToken.None);
        await db.SaveChangesAsync();
        Assert.Equal(FanSubRejections.InvalidReleaseDelivery,
            Assert.IsType<VersionedSaveResult.Rejected>(await delivery.AddLink(
                releaseId, 1, teamId, accountId, "Invalid", "javascript:alert(1)")).Reason);
        Assert.Equal(FanSubRejections.ReleaseDeliveryTooLarge,
            Assert.IsType<VersionedSaveResult.Rejected>(await delivery.AddFile(
                releaseId, 1, teamId, accountId, "large.zip", new byte[5], 4)).Reason);
        Assert.IsType<VersionedSaveResult.NotFound>(await delivery.AddLink(
            releaseId, 1, teamId, Guid.NewGuid(), "Denied", "https://example.org"));

        var commands = new ReleaseCommands(module, files, Substitute.For<IModuleNotifications>());
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Update(
            releaseId, 1, new ReleaseDraft(unitId, "en-US", "Revised")));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await delivery.AddLink(
            releaseId, 1, teamId, accountId, "Stale", "https://example.org"));
        var items = await module.ReleaseDeliveryItems.AsNoTracking()
            .Where(item => EF.Property<Guid>(item, "ReleaseId") == releaseId)
            .Select(item => new { Version = EF.Property<long>(item, "ReleaseVersion"), item.Kind, item.FileId, item.Address })
            .ToArrayAsync();
        Assert.Equal(4, items.Length);
        foreach (var version in new[] { 1L, 2L })
        {
            Assert.Single(items, item => item.Version == version && item.Kind == ReleaseDeliveryKind.File && item.FileId == fileId);
            Assert.Single(items, item => item.Version == version && item.Kind == ReleaseDeliveryKind.MagnetLink && item.Address == magnet);
        }
        var draftFileId = await module.ReleaseDeliveryItems.AsNoTracking()
            .Where(item => EF.Property<Guid>(item, "ReleaseId") == releaseId
                           && EF.Property<long>(item, "ReleaseVersion") == 2 && item.FileId == fileId)
            .Select(item => EF.Property<Guid>(item, VersionedColumns.Key)).SingleAsync();
        await AssertDeliveryPolicyCopied(db, localeStore, draftFileId);

        var catalog = new FanSubCatalogQueries(module);
        var submissions = new FanSubReleaseSubmissionQueries(module);
        var deliveryQueries = new FanSubReleaseDeliveryQueries(module, catalog, submissions);
        Assert.True((await deliveryQueries.ListPublished(Guid.NewGuid())).IsNone());
        Assert.True((await deliveryQueries.ListSubmission(Guid.NewGuid())).IsNone());
        if (db.Database.IsNpgsql())
        {
            await using var weak = await db.Database.BeginTransactionAsync(
                System.Data.IsolationLevel.ReadCommitted);
            await Assert.ThrowsAsync<InvalidOperationException>(() => deliveryQueries.ListDraft(releaseId, 2));
            await weak.RollbackAsync();
        }
        Assert.Equal(2, (await deliveryQueries.ListDraft(releaseId, 2)).Match(() => 0, found => found.Count));
        var removable = Assert.IsType<VersionedSaveResult.Saved>(await delivery.AddLink(
            releaseId, 2, teamId, accountId, "Temporary", "https://example.org/file"));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await delivery.Delete(releaseId, 2, removable.Id.Key, 2));
        var activeRemovable = Assert.Single(
            (await deliveryQueries.ListDraft(releaseId, 2)).GetOrElse([]),
            item => item.Id == removable.Id.Key);
        Assert.Equal(0, activeRemovable.LifecycleToken);
        Assert.IsType<VersionedSaveResult.Saved>(await delivery.DeleteObserved(
            releaseId, 2, removable.Id.Key, 1, activeRemovable.LifecycleToken));
        var deletedRemovable = Assert.Single(
            (await deliveryQueries.ListDraft(releaseId, 2, state: DeletionState.Deleted)).GetOrElse([]));
        Assert.Equal(1, deletedRemovable.LifecycleToken);
        using (module.SoftDelete.IncludeDeleted())
        {
            Assert.True(await module.ReleaseDeliveryItems.IgnoreQueryFilters().OfKey(removable.Id.Key).AnyAsync());
            Assert.True(await module.InDeletionState(module.ReleaseDeliveryItems, DeletionState.Deleted)
                .LatestOf(module.ReleaseDeliveryItems).OfKey(removable.Id.Key).AnyAsync());
        }
        Assert.Equal(HardDeleteResult.Rejected, await delivery.HardDeleteItemObserved(
            releaseId, removable.Id.Key, 1, activeRemovable.LifecycleToken));
        Assert.Equal(HardDeleteResult.Deleted, await delivery.HardDeleteItemObserved(
            releaseId, removable.Id.Key, 1, deletedRemovable.LifecycleToken));
        var duplicateFile = Assert.IsType<VersionedSaveResult.Saved>(await delivery.AddFile(
            releaseId, 2, teamId, accountId, "another.srt", "text"u8.ToArray(), 1024));
        Assert.IsType<VersionedSaveResult.Saved>(await delivery.Delete(releaseId, 2, duplicateFile.Id.Key, 1));
        Assert.Equal(HardDeleteResult.Deleted, await delivery.HardDeleteItem(releaseId, duplicateFile.Id.Key));
        await files.DidNotReceive().DeleteScopedFile(
            FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, Arg.Any<CancellationToken>());
        var orphanId = Guid.NewGuid();
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>()).Returns(orphanId);
        files.GetScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, orphanId, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileMetadata(orphanId, 1, "orphan.srt", "application/octet-stream", 4)));
        files.DeleteScopedFile(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, orphanId, Arg.Any<CancellationToken>())
            .Returns(true);
        var orphan = Assert.IsType<VersionedSaveResult.Saved>(await delivery.AddFile(
            releaseId, 2, teamId, accountId, "orphan.srt", "text"u8.ToArray(), 1024));
        Assert.IsType<VersionedSaveResult.Saved>(await delivery.Delete(releaseId, 2, orphan.Id.Key, 1));
        Assert.Equal(HardDeleteResult.Deleted, await delivery.HardDeleteItem(releaseId, orphan.Id.Key));
        await files.Received(1).DeleteScopedFile(
            FanSubFileTypes.ReleaseDeliveryFiles, releaseId, orphanId, Arg.Any<CancellationToken>());
        var retained = Assert.IsType<VersionedSaveResult.Saved>(await delivery.AddLink(
            releaseId, 2, teamId, accountId, "Retained history", "https://example.org/old"));
        Assert.IsType<VersionedSaveResult.Saved>(await delivery.Delete(releaseId, 2, retained.Id.Key, 1));
        Assert.Equal(2, (await deliveryQueries.ListDraft(releaseId, 2)).Match(() => 0, found => found.Count));

        var submissionCommands = new FanSubReleaseSubmissionCommands(module, TimeProvider.System, Substitute.For<IModuleNotifications>());
        var submitted = Assert.IsType<VersionedSaveResult.Saved>(
            await submissionCommands.Submit(releaseId, 2, teamId, accountId));
        Assert.Equal(HardDeleteResult.Rejected, await delivery.HardDeleteItem(releaseId, retained.Id.Key));
        Assert.Equal(2, (await deliveryQueries.ListSubmission(submitted.Id.Key)).Match(() => 0, found => found.Count));
        Assert.Equal(FanSubRejections.ReleaseFrozen,
            Assert.IsType<VersionedSaveResult.Rejected>(await delivery.AddLink(
                releaseId, 2, teamId, accountId, "Frozen", "https://example.org")).Reason);
        Assert.IsType<VersionedSaveResult.Saved>(await submissionCommands.Review(
            submitted.Id.Key, 1, Guid.NewGuid(), FanSubReleaseSubmissionStatus.Approved, None));
        files.OpenScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, 1024, Arg.Any<CancellationToken>())
            .Returns(None);
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Publish(releaseId, 2, 1024, 1024));
        files.OpenScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, 1024, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileContent("application/octet-stream", "text"u8.ToArray())));
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Publish(releaseId, 2, 1024, 1024));
        Assert.True((await deliveryQueries.ListDraft(releaseId, 2)).IsNone());
        var published = (await deliveryQueries.ListPublished(releaseId)).Match(
            () => throw new InvalidOperationException("Published release not found."), found => found);
        Assert.Equal(2, published.Count);
        Assert.All(published, item => Assert.Equal(3, item.ReleaseVersion));
        var publishedFileId = await module.ReleaseDeliveryItems.AsNoTracking()
            .Where(item => EF.Property<Guid>(item, "ReleaseId") == releaseId
                           && EF.Property<long>(item, "ReleaseVersion") == 3 && item.FileId == fileId)
            .Select(item => EF.Property<Guid>(item, VersionedColumns.Key)).SingleAsync();
        await AssertDeliveryPolicyCopied(db, localeStore, publishedFileId);
        Assert.Equal(2, (await deliveryQueries.ListSubmission(submitted.Id.Key)).Match(() => 0, found => found.Count));
        Assert.False(await module.ReleaseArchiveRecords.AnyAsync(
            archive => EF.Property<Guid>(archive, VersionedColumns.Key) == releaseId));
    }

    private static async Task AssertDeliveryPolicyCopied(DbContext db, IContentLocaleStore locales, Guid itemId)
    {
        var restriction = await db.Set<ContentRestriction>().AsNoTracking()
            .SingleAsync(row => row.EntityType == nameof(ReleaseDeliveryItem)
                                && EF.Property<Guid>(row, ContentRestrictionConfiguration.EntityIdProperty) == itemId);
        Assert.Equal(18, restriction.MinimumAge);
        Assert.Equal("hu-HU", (await locales.FindContentLocale(nameof(ReleaseDeliveryItem), itemId, CancellationToken.None))
            .Match(() => "", locale => locale));
    }

    private static async Task ExerciseOwnerScopedFileCleanup(IFanSubContext module)
    {
        var db = module.Context;
        var releasePropertyId = Guid.NewGuid();
        var releaseProperty = new IntellectualProperty("Cleanup release property", "");
        db.Add(releaseProperty);
        db.Entry(releaseProperty).StampVersionedKey(releasePropertyId, 1);
        var releaseWorkId = Guid.NewGuid();
        var releaseWork = new Work("Cleanup release work", "", WorkKind.AnimeSeries);
        db.Add(releaseWork);
        db.Entry(releaseWork).StampVersionedKey(releaseWorkId, 1);
        db.Entry(releaseWork).Property<Guid>("IntellectualPropertyId").CurrentValue = releasePropertyId;
        var unitId = Guid.NewGuid();
        var unit = new WorkUnit("Cleanup unit", 1);
        db.Add(unit);
        db.Entry(unit).StampVersionedKey(unitId, 1);
        db.Entry(unit).Property<Guid>("WorkId").CurrentValue = releaseWorkId;
        db.Entry(unit).Property<Guid?>(IntellectualPropertyConfiguration.CoverImageIdProperty).CurrentValue =
            Guid.NewGuid();

        var releaseId = Guid.NewGuid();
        var release = new Release("en-US", ReleaseStatus.Draft, "");
        db.Add(release);
        db.Entry(release).StampVersionedKey(releaseId, 1);
        db.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = unitId;

        var teamId = Guid.NewGuid();
        var team = new FanSubTeam("Cleanup team", $"cleanup-{teamId:N}"[..16], ["Member"], "");
        db.Add(team);
        db.Entry(team).StampVersionedKey(teamId, 1);
        db.Entry(team).Property<Guid?>("LogoId").CurrentValue = Guid.NewGuid();
        await db.SaveChangesAsync();

        var files = Substitute.For<IModuleFiles>();
        files.DeleteScoped(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask);
        var logoId = Guid.NewGuid();
        files.Exists(FanSubFileTypes.TeamLogos, logoId, Arg.Any<CancellationToken>()).Returns(true);
        files.GetScoped(FanSubFileTypes.TeamLogos, teamId, logoId, Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileMetadata(logoId, 1, "logo.png", "image/png", 1)));
        files.Attach(FanSubFileTypes.TeamLogos, teamId, Arg.Any<IReadOnlyCollection<Guid>>(),
                Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Assert.NotNull(db.Database.CurrentTransaction);
                return Task.CompletedTask;
            });
        var teamCommands = new FanSubTeamCommands(module, files);
        Assert.IsType<VersionedSaveResult.Saved>(await teamCommands.Update(
            teamId,
            1,
            new FanSubTeamDraft("Cleanup team", $"cleanup-{teamId:N}"[..16], ["Member"], None,
                "Cleanup team profile.", Some(logoId))));
        Assert.True(await teamCommands.Delete(teamId));
        db.ChangeTracker.Clear();
        Assert.Equal(HardDeleteResult.Deleted, await teamCommands.HardDelete(teamId));
        var releaseCommands = new ReleaseCommands(module, files, Substitute.For<IModuleNotifications>());
        Assert.True(await releaseCommands.Delete(releaseId));
        db.ChangeTracker.Clear();
        Assert.Equal(HardDeleteResult.Deleted, await releaseCommands.HardDelete(releaseId));

        await files.Received(1).DeleteScoped(FanSubFileTypes.TeamLogos, teamId, Arg.Any<CancellationToken>());
        await files.Received(1).DeleteScoped(FanSubFileTypes.ReleasePages, releaseId, Arg.Any<CancellationToken>());
        await files.Received(1).DeleteScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId,
            Arg.Any<CancellationToken>());
        await files.Received(1).DeleteScoped(FanSubFileTypes.ReleaseDownloads, releaseId,
            Arg.Any<CancellationToken>());
    }

    private static async Task ExercisePostgresTeamLifecycleRace(
        DbContextOptions<WebContextPostgres> options)
    {
        var files = Substitute.For<IModuleFiles>();
        Guid teamId;
        var initial = new FanSubTeamDraft(
            "Lifecycle race", Guid.NewGuid().ToString("N")[..16], [], None, "Original profile", None);
        await using (var seed = new WebContextPostgres(options, WebToolsModules.Catalog))
        {
            teamId = Assert.IsType<VersionedSaveResult.Saved>(
                await new FanSubTeamCommands(seed, files).Create(initial)).Id.Key;
        }

        await using var deleting = new WebContextPostgres(options, WebToolsModules.Catalog);
        await using var editing = new WebContextPostgres(options, WebToolsModules.Catalog);
        await using var deletion =
            await deleting.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.Equal(
            VersionedLifecycleResult.Applied,
            await new FanSubTeamCommands(deleting, files).DeleteObserved(teamId, 1, 0));
        await using var edit =
            await editing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.IsType<VersionedSaveResult.Saved>(
            await new FanSubTeamCommands(editing, files).Update(
                teamId, 1, initial with { FullName = "Edited during delete", Description = "Edited profile" }));
        await edit.CommitAsync();

        var exception = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => deletion.CommitAsync());
        Assert.Equal(Npgsql.PostgresErrorCodes.SerializationFailure, exception.SqlState);

        await using var verify = new WebContextPostgres(options, WebToolsModules.Catalog);
        var visible = (await new FanSubCatalogQueries(verify).FindTeam(teamId)).Match(
            () => throw new InvalidOperationException("Team not found."),
            value => value);
        Assert.Equal(2, visible.Version);
        Assert.Equal("Edited during delete", visible.FullName);
        Assert.Equal(
            VersionedLifecycleResult.Conflict,
            await new FanSubTeamCommands(verify, files).DeleteObserved(teamId, 1, 0));
    }

    private static async Task ExercisePostgresReleaseLifecycleRace(
        DbContextOptions<WebContextPostgres> options)
    {
        var files = Substitute.For<IModuleFiles>();
        var unitId = Guid.NewGuid();
        var draft = new ReleaseDraft(unitId, "en-US", "Original description");
        Guid releaseId;
        await using (var seed = new WebContextPostgres(options, WebToolsModules.Catalog))
        {
            var property = new IntellectualProperty("Release race property", "");
            var propertyId = Guid.NewGuid();
            seed.Add(property);
            seed.Entry(property).StampVersionedKey(propertyId, 1);
            var work = new Work("Release race work", "", WorkKind.AnimeSeries);
            var workId = Guid.NewGuid();
            seed.Add(work);
            seed.Entry(work).StampVersionedKey(workId, 1);
            seed.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
            var unit = new WorkUnit("Episode", 1);
            seed.Add(unit);
            seed.Entry(unit).StampVersionedKey(unitId, 1);
            seed.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
            await seed.SaveChangesAsync();
            releaseId = Assert.IsType<VersionedSaveResult.Saved>(
                await new ReleaseCommands(seed, files, Substitute.For<IModuleNotifications>()).Create(draft)).Id.Key;
        }

        await using var deleting = new WebContextPostgres(options, WebToolsModules.Catalog);
        await using var editing = new WebContextPostgres(options, WebToolsModules.Catalog);
        await using var deletion =
            await deleting.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.Equal(
            VersionedLifecycleResult.Applied,
            await new ReleaseCommands(deleting, files, Substitute.For<IModuleNotifications>()).DeleteObserved(releaseId, 1, 0));
        await using var edit =
            await editing.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable);
        Assert.IsType<VersionedSaveResult.Saved>(
            await new ReleaseCommands(editing, files, Substitute.For<IModuleNotifications>()).Update(
                releaseId, 1, draft with { Description = "Edited during delete" }));
        await edit.CommitAsync();

        var exception = await Assert.ThrowsAsync<Npgsql.PostgresException>(() => deletion.CommitAsync());
        Assert.Equal(Npgsql.PostgresErrorCodes.SerializationFailure, exception.SqlState);

        await using var verify = new WebContextPostgres(options, WebToolsModules.Catalog);
        var visible = Assert.Single((await new FanSubCatalogQueries(verify).ListReleases(
            new ListRequest(new Flipper(1, 10), None, None), Some(unitId))).Results.GetOrElse([]));
        Assert.Equal(2, visible.Version);
        Assert.Equal("Edited during delete", visible.Description);
        Assert.Equal(
            VersionedLifecycleResult.Conflict,
            await new ReleaseCommands(verify, files, Substitute.For<IModuleNotifications>()).DeleteObserved(releaseId, 1, 0));
    }

    private static async Task ExerciseTeamLifecycle(IFanSubContext module)
    {
        var commands = new FanSubTeamCommands(module, Substitute.For<IModuleFiles>());
        var id = Guid.NewGuid();
        var draft = new FanSubTeamDraft("Lifecycle team", id.ToString("N")[..16], [], None, "Lifecycle test", None);
        var created = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(draft));
        var queries = new FanSubCatalogQueries(module);
        var request = new ListRequest(new Flipper(1, 10), Some("Lifecycle team"), None);

        var active = Assert.Single((await queries.ListTeams(request, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(created.Id.Key, active.Id);
        Assert.Equal(0, active.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await commands.DeleteObserved(active.Id, active.Version, active.LifecycleToken));

        var deleted = Assert.Single((await queries.ListTeams(
            request, DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(1, deleted.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await commands.RestoreObserved(deleted.Id, deleted.Version, deleted.LifecycleToken));

        var restored = Assert.Single((await queries.ListTeams(request, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(2, restored.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await commands.DeleteObserved(restored.Id, restored.Version, restored.LifecycleToken));

        var deletedAgain = Assert.Single((await queries.ListTeams(
            request, DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(3, deletedAgain.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Conflict,
            await commands.RestoreObserved(deletedAgain.Id, deletedAgain.Version, deleted.LifecycleToken));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await commands.HardDeleteObserved(deletedAgain.Id, deletedAgain.Version, deletedAgain.LifecycleToken));
    }

    private static async Task ExerciseReleaseLifecycle(IFanSubContext module)
    {
        var db = module.Context;
        var propertyId = Guid.NewGuid();
        var property = new IntellectualProperty("Release lifecycle property", "");
        db.Add(property);
        db.Entry(property).StampVersionedKey(propertyId, 1);
        var workId = Guid.NewGuid();
        var work = new Work("Release lifecycle work", "", WorkKind.Manga);
        db.Add(work);
        db.Entry(work).StampVersionedKey(workId, 1);
        db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        var unitId = Guid.NewGuid();
        var unit = new WorkUnit("Episode", 1);
        db.Add(unit);
        db.Entry(unit).StampVersionedKey(unitId, 1);
        db.Entry(unit).Property<Guid>("WorkId").CurrentValue = workId;
        await db.SaveChangesAsync();

        var files = Substitute.For<IModuleFiles>();
        var commands = new ReleaseCommands(module, files, Substitute.For<IModuleNotifications>());
        var created = Assert.IsType<VersionedSaveResult.Saved>(
            await commands.Create(new ReleaseDraft(unitId, "en-US", "Lifecycle")));
        var pageId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var page = new ReleasePage(imageId, "reference.png", 0);
        db.Add(page);
        db.Entry(page).StampVersionedKey(pageId, 1);
        db.Entry(page).Property<Guid>("ReleaseId").CurrentValue = created.Id.Key;
        db.Entry(page).Property<long>("ReleaseVersion").CurrentValue = created.Id.Version;
        var checklist = new ReleaseChecklistItem("Retained checklist item", "en-US", false);
        db.Add(checklist);
        db.Entry(checklist).StampVersionedKey(Guid.NewGuid(), 1);
        db.Entry(checklist).Property<Guid>("ReleaseId").CurrentValue = created.Id.Key;
        db.Entry(checklist).Property<long>("ReleaseVersion").CurrentValue = created.Id.Version;
        var archive = new ReleaseArchiveRecord(Guid.NewGuid(), "{}");
        db.Add(archive);
        db.Entry(archive).StampVersionedKey(created.Id.Key, created.Id.Version);
        await db.SaveChangesAsync();

        var pageFiles = Substitute.For<IModuleFiles>();
        var pageCommands = new ReleasePageCommands(
            module, pageFiles, Substitute.For<IFanSubTeamMemberAccountLinkQueries>());
        var pageQueries = new FanSubReleasePageQueries(module);
        var activePage = Assert.Single((await pageQueries.ListDraft(created.Id.Key, created.Id.Version)).GetOrElse([]));
        Assert.Equal(0, activePage.LifecycleToken);
        Assert.IsType<VersionedSaveResult.Saved>(await pageCommands.DeleteDraftPageObserved(
            created.Id.Key, created.Id.Version, activePage.Id, activePage.Version, activePage.LifecycleToken));
        var deletedPage = Assert.Single((await pageQueries.ListDraft(
            created.Id.Key, created.Id.Version, state: DeletionState.Deleted)).GetOrElse([]));
        Assert.Equal(1, deletedPage.LifecycleToken);
        Assert.Equal(HardDeleteResult.Rejected, await pageCommands.HardDeletePageObserved(
            created.Id.Key, created.Id.Version, deletedPage.Id, deletedPage.Version, deletedPage.LifecycleToken));
        await pageFiles.DidNotReceive().DeleteScopedFile(
            FanSubFileTypes.ReleasePages, created.Id.Key, imageId, Arg.Any<CancellationToken>());

        var queries = new FanSubCatalogQueries(module);
        var request = new ListRequest(new Flipper(1, 10), None, None);

        var active = Assert.Single((await queries.ListReleases(
            request, Some(unitId), includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(created.Id.Key, active.Id);
        Assert.Equal(0, active.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await commands.DeleteObserved(active.Id, active.Version, active.LifecycleToken));

        var deleted = Assert.Single((await queries.ListReleases(
            request, Some(unitId), state: DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(1, deleted.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await commands.RestoreObserved(deleted.Id, deleted.Version, deleted.LifecycleToken));

        var restored = Assert.Single((await queries.ListReleases(
            request, Some(unitId), includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(2, restored.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Applied,
            await commands.DeleteObserved(restored.Id, restored.Version, restored.LifecycleToken));

        var deletedAgain = Assert.Single((await queries.ListReleases(
            request, Some(unitId), state: DeletionState.Deleted, includeLifecycleTokens: true)).Results.GetOrElse([]));
        Assert.Equal(3, deletedAgain.LifecycleToken);
        Assert.Equal(VersionedLifecycleResult.Conflict,
            await commands.RestoreObserved(deletedAgain.Id, deletedAgain.Version, deleted.LifecycleToken));
        Assert.Equal(VersionedLifecycleResult.Conflict,
            await commands.HardDeleteObserved(deletedAgain.Id, deletedAgain.Version, deleted.LifecycleToken));
        Assert.Equal(VersionedLifecycleResult.Rejected,
            await commands.HardDeleteObserved(
                deletedAgain.Id, deletedAgain.Version, deletedAgain.LifecycleToken));
        Assert.True(await module.ReleaseChecklistItems.IgnoreQueryFilters().AnyAsync(
            item => EF.Property<Guid>(item, "ReleaseId") == created.Id.Key));
        await files.DidNotReceive().DeleteScoped(
            Arg.Any<string>(), created.Id.Key, Arg.Any<CancellationToken>());

        var historicalReleaseId = Guid.NewGuid();
        var publishedHistory = new Release("en-US", ReleaseStatus.Published, "Published version");
        db.Add(publishedHistory);
        db.Entry(publishedHistory).StampVersionedKey(historicalReleaseId, 1);
        db.Entry(publishedHistory).Property<Guid>("WorkUnitId").CurrentValue = unitId;
        var draftRevision = new Release("en-US", ReleaseStatus.Draft, "Current draft");
        db.Add(draftRevision);
        db.Entry(draftRevision).StampVersionedKey(historicalReleaseId, 2);
        db.Entry(draftRevision).Property<Guid>("WorkUnitId").CurrentValue = unitId;
        var thanks = new NewsThank(Guid.NewGuid(), historicalReleaseId, 1, Guid.NewGuid());
        db.Add(thanks);
        await db.SaveChangesAsync();

        Assert.False(await module.ReleaseArchiveRecords.IgnoreQueryFilters().AnyAsync(
            item => EF.Property<Guid>(item, VersionedColumns.Key) == historicalReleaseId));
        Assert.Equal(VersionedLifecycleResult.Applied,
            await commands.DeleteObserved(historicalReleaseId, 2, 0));
        var deletedHistorical = (await queries.ListReleases(
                request, Some(unitId), state: DeletionState.Deleted, includeLifecycleTokens: true))
            .Results.GetOrElse([])
            .Single(item => item.Id == historicalReleaseId);
        Assert.Equal(VersionedLifecycleResult.Rejected,
            await commands.HardDeleteObserved(
                deletedHistorical.Id, deletedHistorical.Version, deletedHistorical.LifecycleToken));
        Assert.True(await db.Set<NewsThank>().AnyAsync(item =>
            item.NewsId == thanks.NewsId
            && item.ReleaseId == historicalReleaseId
            && item.ReleaseVersion == 1
            && item.UserId == thanks.UserId));
        await files.DidNotReceive().DeleteScoped(
            Arg.Any<string>(), historicalReleaseId, Arg.Any<CancellationToken>());
    }

    private static async Task Exercise(IFanSubContext module)
    {
        var db = module.Context;
        var teamId = Guid.NewGuid();
        var emptyTeamId = Guid.NewGuid();
        var deletedTeamId = Guid.NewGuid();
        var hiddenOnlyTeamId = Guid.NewGuid();
        var logoId = Guid.NewGuid();
        Add(new FanSubTeam("Former team name", "OLD", [], ""), teamId);
        var currentTeam = new FanSubTeam("Alpha translators", "ALPHA", ["Member"], "Public profile");
        Add(currentTeam, teamId, 2);
        db.Entry(currentTeam).Property<Guid?>("LogoId").CurrentValue = logoId;
        db.Entry(currentTeam).Property<string?>("WebsiteUrl").CurrentValue = "https://example.org";
        Add(new FanSubTeam("Beta newcomers", "BETA", [], ""), emptyTeamId);
        Add(new FanSubTeam("Deleted team", "DELETED", [], ""), deletedTeamId);
        Add(new FanSubTeam("Hidden-only team", "HIDDEN", [], ""), hiddenOnlyTeamId);
        var propertyId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var unitId = Guid.NewGuid();
        var hiddenWorkId = Guid.NewGuid();
        var localizedUnitId = Guid.NewGuid();
        Add(new IntellectualProperty("Story", ""), propertyId);
        AddWork(workId);
        AddWorkTeamAssignment(Guid.NewGuid(), workId, teamId);
        AddWorkTeamAssignment(Guid.NewGuid(), workId, emptyTeamId);
        AddWorkTeamAssignment(Guid.NewGuid(), workId, deletedTeamId);
        AddWork(hiddenWorkId);
        AddUnit(unitId, workId);
        AddUnit(localizedUnitId, workId);
        var hiddenUnitId = Guid.NewGuid();
        AddUnit(hiddenUnitId, hiddenWorkId);
        var publishedId = AddRelease(unitId, "en-US", ReleaseStatus.Published);
        AddRelease(unitId, "en-US", ReleaseStatus.Draft, publishedId, 2);
        Membership(publishedId, 1, teamId);
        Membership(publishedId, 1, teamId);
        Membership(publishedId, 2, teamId);
        Membership(AddRelease(unitId, "hu-HU", ReleaseStatus.Published), 1, teamId);
        Membership(AddRelease(unitId, "fr-FR", ReleaseStatus.Draft), 1, teamId);
        Membership(AddRelease(hiddenUnitId, "de-DE", ReleaseStatus.Published), 1, teamId);
        Membership(AddRelease(hiddenUnitId, "de-DE", ReleaseStatus.Published), 1, hiddenOnlyTeamId);
        Membership(AddRelease(localizedUnitId, "ja-JP", ReleaseStatus.Published), 1, teamId);
        var hiddenReleaseId = AddRelease(unitId, "it-IT", ReleaseStatus.Published);
        Membership(hiddenReleaseId, 1, teamId);
        var deletedReleaseId = AddRelease(unitId, "es-ES", ReleaseStatus.Published);
        Membership(deletedReleaseId, 1, teamId);
        var staleReleaseId = AddRelease(unitId, "pt-PT", ReleaseStatus.Published);
        Membership(staleReleaseId, 9, teamId);
        var missingTeamVersion = AddRelease(unitId, "nl-NL", ReleaseStatus.Published);
        Membership(missingTeamVersion, 1, teamId, 99);
        Membership(publishedId, 1, deletedTeamId);
        var deletedMembershipId = Membership(AddRelease(unitId, "pl-PL", ReleaseStatus.Published), 1, teamId);
        var genreId = Guid.NewGuid();
        var hiddenGenreId = Guid.NewGuid();
        var unusedGenreId = Guid.NewGuid();
        Add(new Genre("Adventure"), genreId);
        Add(new Genre("Hidden genre"), hiddenGenreId);
        Add(new Genre("Unused genre"), unusedGenreId);
        GenreAssignment(genreId, workId);
        GenreAssignment(hiddenGenreId, hiddenWorkId);
        await db.SaveChangesAsync();
        await db.MarkSoftDeletedAsync(module.FanSubTeams.OfKey(deletedTeamId));
        await db.MarkSoftDeletedAsync(module.Releases.OfKey(deletedReleaseId));
        await db.MarkSoftDeletedAsync(module.ReleaseTeamMemberships.OfKey(deletedMembershipId));
        await db.SaveChangesAsync();
        var assignmentQueries = new FanSubWorkTeamAssignmentQueries(module);
        var assignmentPage = await assignmentQueries.ListForWork(workId, Request(1, 1));
        Assert.Equal(2, assignmentPage.Total);
        Assert.Equal(2, assignmentPage.PageCount);
        Assert.Equal(teamId, Assert.Single(assignmentPage.Results.GetOrElse([])).TeamId);
        var secondAssignmentPage = await assignmentQueries.ListForWork(workId, Request(2, 1));
        Assert.Equal(emptyTeamId, Assert.Single(secondAssignmentPage.Results.GetOrElse([])).TeamId);
        var searchedAssignment = await assignmentQueries.ListForWork(workId, Request(1, 10, "beta"));
        Assert.Equal(emptyTeamId, Assert.Single(searchedAssignment.Results.GetOrElse([])).TeamId);
        Assert.Empty((await assignmentQueries.ListForWork(workId, Request(1, 10, "deleted")))
            .Results.GetOrElse([]));
        var activeAssignments = await assignmentQueries.ListForWork(
            workId, Request(1, 10), teamIsDeleted: Some(false));
        Assert.Equal(2, activeAssignments.Total);
        var inactiveAssignments = await assignmentQueries.ListForWork(
            workId, Request(1, 10), teamIsDeleted: Some(true));
        Assert.Equal(0, inactiveAssignments.Total);
        var restriction = Assert.IsAssignableFrom<IContentRestrictionContext>(db);
        restriction.HiddenContentIds = [hiddenWorkId, hiddenReleaseId];
        var locale = Assert.IsAssignableFrom<IContentLocaleContext>(db);
        locale.IncludeAllContentLocales = false;
        locale.HiddenLocaleContentKeys = [$"{nameof(WorkUnit)}:{localizedUnitId:D}"];
        var queries = new FanSubCatalogQueries(module);
        var all = await queries.ListPublicTeams(Request(1, 1));
        Assert.Equal(3, all.Total);
        var first = Assert.Single(all.Results.GetOrElse([]));
        Assert.Equal(teamId, first.Id);
        Assert.Equal("Alpha translators", first.FullName);
        Assert.Equal(logoId, first.LogoId.GetOrElse(Guid.Empty));
        Assert.Equal("https://example.org", first.WebsiteUrl.GetOrElse(""));
        Assert.Equal(emptyTeamId, Assert.Single((await queries.ListPublicTeams(Request(2, 1))).Results.GetOrElse([])).Id);
        Assert.Empty((await queries.ListPublicTeams(Request(int.MaxValue, 100))).Results.GetOrElse([]));
        Assert.Equal(teamId, Assert.Single((await queries.ListPublicTeams(Request(1, 10, " alpha "))).Results.GetOrElse([])).Id);
        Assert.Equal(1, (await queries.ListPublicTeams(Request(1, 1), Some(" EN-us "))).Total);
        Assert.Equal(1, (await queries.ListPublicTeams(Request(1, 1), Some(" en "))).Total);
        Assert.Equal(1, (await queries.ListPublicTeams(Request(1, 1), Some("hu"))).Total);
        Assert.Equal(0, (await queries.ListPublicTeams(Request(1, 1), Some("ja"))).Total);
        Assert.Equal(0, (await queries.ListPublicTeams(Request(1, 1), Some("fr"))).Total);
        Assert.Equal(0, (await queries.ListPublicTeams(Request(1, 1), Some("it"))).Total);
        Assert.Equal(0, (await queries.ListPublicTeams(Request(1, 1), Some("de"))).Total);
        Assert.Equal(0, (await queries.ListPublicTeams(Request(1, 1), Some("en-GB"))).Total);
        Assert.Equal(0, (await queries.ListPublicTeams(Request(1, 1), Some("ja-JP"))).Total);
        Assert.Equal(0, (await queries.ListPublicTeams(Request(1, 1), Some("fr-FR"))).Total);
        var stats = (await queries.ListPublicTeamStatistics([teamId, emptyTeamId, hiddenOnlyTeamId, deletedTeamId]))
            .ToDictionary(item => item.TeamId);
        Assert.Equal(2, stats[teamId].ReleaseCount);
        Assert.Equal(1, stats[teamId].WorkCount);
        Assert.Equal(["en-US", "hu-HU"], stats[teamId].Languages);
        foreach (var id in new[] { emptyTeamId, hiddenOnlyTeamId, deletedTeamId })
        {
            Assert.Equal(0, stats[id].ReleaseCount);
            Assert.Equal(0, stats[id].WorkCount);
            Assert.Empty(stats[id].Languages);
        }
        Assert.Empty(await queries.ListPublicTeamStatistics([]));
        var choices = await queries.ListPublicCatalogFilterChoices();
        Assert.Equal(["Alpha translators"], choices.Teams);
        Assert.Equal(teamId, Assert.Single(choices.TeamItems).Id);
        Assert.Equal(["Adventure"], choices.Genres);
        Assert.Equal(1, (await queries.ListPublicIntellectualProperties(
            Request(1, 10),
            filters: new(Some(choices.Teams[0]), Some(choices.Genres[0]), None, None))).Total);

        var similarlyNamedTeamId = Guid.NewGuid();
        var otherPropertyId = Guid.NewGuid();
        var otherWorkId = Guid.NewGuid();
        var otherUnitId = Guid.NewGuid();
        Add(new FanSubTeam("Alpha translators two", "ALPHA", [], ""), similarlyNamedTeamId);
        Add(new IntellectualProperty("Other story", ""), otherPropertyId);
        var otherWork = new Work("Other work", "", WorkKind.Manga);
        Add(otherWork, otherWorkId);
        db.Entry(otherWork).Property<Guid>("IntellectualPropertyId").CurrentValue = otherPropertyId;
        AddUnit(otherUnitId, otherWorkId);
        Membership(AddRelease(otherUnitId, "en-US", ReleaseStatus.Published), 1, similarlyNamedTeamId);
        await db.SaveChangesAsync();
        var selectedTeam = await queries.ListPublicIntellectualProperties(
            Request(1, 10), filters: new(None, None, None, None, Some(teamId)));
        Assert.Equal(propertyId, Assert.Single(selectedTeam.Results.GetOrElse([])).Id);
        var otherTeam = await queries.ListPublicIntellectualProperties(
            Request(1, 10), filters: new(None, None, None, None, Some(similarlyNamedTeamId)));
        Assert.Equal(otherPropertyId, Assert.Single(otherTeam.Results.GetOrElse([])).Id);
        Assert.Equal(0, (await queries.ListPublicIntellectualProperties(
            Request(1, 10), filters: new(None, None, None, None, Some(hiddenOnlyTeamId)))).Total);
        Assert.Equal(0, (await queries.ListPublicIntellectualProperties(
            Request(1, 10), filters: new(None, None, None, None, Some(deletedTeamId)))).Total);

        var otherWorkInStory = Guid.NewGuid();
        var otherUnitInStory = Guid.NewGuid();
        AddWork(otherWorkInStory);
        AddUnit(otherUnitInStory, otherWorkInStory);
        var otherReleaseInStory = AddRelease(otherUnitInStory, "en-US", ReleaseStatus.Published);
        Membership(otherReleaseInStory, 1, similarlyNamedTeamId);
        var otherReleaseInSameUnit = AddRelease(unitId, "ko-KR", ReleaseStatus.Published);
        Membership(otherReleaseInSameUnit, 1, similarlyNamedTeamId);
        await db.SaveChangesAsync();
        var teamCatalog = (await queries.FindPublicIntellectualPropertyCatalog(
            propertyId, teamId: Some(teamId))).ToNullable()!;
        var selectedWork = Assert.Single(teamCatalog.Works);
        Assert.Equal(workId, selectedWork.Id);
        Assert.DoesNotContain(selectedWork.Units.SelectMany(unit => unit.Releases),
            release => release.Id == otherReleaseInSameUnit);
        var selectedReleases = await queries.ListPublicReleases(propertyId, new Flipper(1, 100),
            teamId: Some(teamId));
        Assert.DoesNotContain(selectedReleases.Results.GetOrElse([]),
            release => release.Id == otherReleaseInSameUnit || release.Id == otherReleaseInStory);
        var otherCatalog = (await queries.FindPublicIntellectualPropertyCatalog(
            propertyId, teamId: Some(similarlyNamedTeamId))).ToNullable()!;
        Assert.Equal(2, otherCatalog.Works.Count);
        Assert.Contains(otherCatalog.Works.SelectMany(work => work.Units).SelectMany(unit => unit.Releases),
            release => release.Id == otherReleaseInSameUnit);
        var selectedCard = Assert.Single(await queries.ListPublicCatalogCardData([propertyId], teamId: Some(teamId)));
        Assert.Equal(teamId, Assert.Single(selectedCard.Teams).Id);
        Assert.DoesNotContain("ko-KR", selectedCard.Languages);
        Assert.Empty((await queries.FindPublicIntellectualPropertyCatalog(
            propertyId, teamId: Some(Guid.NewGuid()))).ToNullable()!.Works);

        var pendingTeamId = Guid.NewGuid();
        var rejectedTeamId = Guid.NewGuid();
        var pendingRequestId = Guid.NewGuid();
        Add(new FanSubTeam("Pending team", "PENDING", [], ""), pendingTeamId);
        Add(new FanSubTeam("Rejected team", "REJECTED", [], ""), rejectedTeamId);
        Registration(pendingRequestId, 1, pendingTeamId, FanSubTeamRegistrationStatus.Pending);
        Registration(Guid.NewGuid(), 1, rejectedTeamId, FanSubTeamRegistrationStatus.Rejected);
        Membership(AddRelease(unitId, "en-US", ReleaseStatus.Published), 1, pendingTeamId);
        var pendingDraftId = AddRelease(unitId, "en-US", ReleaseStatus.Draft);
        Membership(pendingDraftId, 1, pendingTeamId);
        await db.SaveChangesAsync();
        var submissionCommands = new FanSubReleaseSubmissionCommands(module, TimeProvider.System, Substitute.For<IModuleNotifications>());
        var blockedSubmission = await submissionCommands.Submit(pendingDraftId, 1, pendingTeamId, Guid.NewGuid());
        Assert.Equal(FanSubRejections.TeamNotEligibleForSubmission,
            Assert.IsType<VersionedSaveResult.Rejected>(blockedSubmission).Reason);
        var registrationQueries = new FanSubTeamRegistrationQueries(module);
        var foundRegistrations = await registrationQueries.List(Request(1, 1, " pending "), Some(FanSubTeamRegistrationStatus.Pending));
        Assert.Equal(1, foundRegistrations.Total);
        Assert.Equal(pendingTeamId, Assert.Single(foundRegistrations.Results.GetOrElse([])).TeamId);
        Assert.Equal(0, (await registrationQueries.List(Request(1, 1, "pending"), Some(FanSubTeamRegistrationStatus.Rejected))).Total);
        Assert.True((await queries.FindPublicTeam(pendingTeamId)).IsNone());
        Assert.True((await queries.FindPublicTeam(rejectedTeamId)).IsNone());
        Assert.Empty((await queries.ListPublicTeams(Request(1, 10, "Pending team"))).Results.GetOrElse([]));
        Assert.DoesNotContain((await queries.ListPublicCatalogFilterChoices()).TeamItems, team => team.Id == pendingTeamId);
        Assert.Equal(0, (await queries.ListPublicIntellectualProperties(
            Request(1, 10), filters: new(None, None, None, None, Some(pendingTeamId)))).Total);
        Assert.DoesNotContain(Assert.Single(await queries.ListPublicCatalogCardData([propertyId])).Teams,
            team => team.Id == pendingTeamId);
        Registration(pendingRequestId, 2, pendingTeamId, FanSubTeamRegistrationStatus.Approved);
        await db.SaveChangesAsync();
        Assert.False((await queries.FindPublicTeam(pendingTeamId)).IsNone());
        var savedSubmission = Assert.IsType<VersionedSaveResult.Saved>(await submissionCommands.Submit(
            pendingDraftId, 1, pendingTeamId, Guid.NewGuid()));
        Assert.Equal(pendingTeamId, Assert.Single((await queries.ListPublicTeams(
            Request(1, 10, "Pending team"))).Results.GetOrElse([])).Id);
        Assert.Equal(1, (await queries.ListPublicIntellectualProperties(
            Request(1, 10), filters: new(None, None, None, None, Some(pendingTeamId)))).Total);
        Add(new FanSubTeam("Updated pending team", "PENDING", [], ""), pendingTeamId, 2);
        await db.SaveChangesAsync();
        Assert.True((await queries.FindPublicTeam(pendingTeamId)).IsNone());
        var registrationCommands = new FanSubTeamRegistrationCommands(
            module, Substitute.For<IVersionedCommands<FanSubTeamDraft>>(), TimeProvider.System,
            Substitute.For<IModuleNotifications>());
        var moderator = Guid.NewGuid();
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await registrationCommands.RequestCurrentProfileReview(pendingRequestId, 1, moderator));
        var queued = Assert.IsType<VersionedSaveResult.Saved>(
            await registrationCommands.RequestCurrentProfileReview(pendingRequestId, 2, moderator));
        Assert.True((await queries.FindPublicTeam(pendingTeamId)).IsNone());
        var currentRequest = (await registrationQueries.Find(queued.Id.Key)).ToNullable()!;
        Assert.Equal(2, currentRequest.TeamVersion);
        Assert.Equal(FanSubTeamRegistrationStatus.Pending, currentRequest.Status);
        Assert.Equal(moderator, currentRequest.SubmittedBy);
        Assert.IsType<VersionedSaveResult.Rejected>(
            await registrationCommands.RequestCurrentProfileReview(pendingRequestId, 2, moderator));
        Assert.IsType<VersionedSaveResult.Saved>(await registrationCommands.Review(
            queued.Id.Key, queued.Id.Version, moderator, FanSubTeamRegistrationStatus.Approved, None));
        Assert.False((await queries.FindPublicTeam(pendingTeamId)).IsNone());
        Registration(pendingRequestId, 3, pendingTeamId, FanSubTeamRegistrationStatus.Rejected);
        await db.SaveChangesAsync();
        var blockedReview = await submissionCommands.Review(savedSubmission.Id.Key, savedSubmission.Id.Version,
            Guid.NewGuid(), FanSubReleaseSubmissionStatus.Approved, None);
        Assert.Equal(FanSubRejections.TeamNotEligibleForSubmission,
            Assert.IsType<VersionedSaveResult.Rejected>(blockedReview).Reason);
        var previouslyApproved = new FanSubReleaseSubmission(Guid.NewGuid(), FanSubReleaseSubmissionStatus.Approved);
        Add(previouslyApproved, savedSubmission.Id.Key, 2);
        db.Entry(previouslyApproved).Property<Guid>("ReleaseId").CurrentValue = pendingDraftId;
        db.Entry(previouslyApproved).Property<long>("ReleaseVersion").CurrentValue = 1;
        db.Entry(previouslyApproved).Property<Guid>("SubmitterTeamId").CurrentValue = pendingTeamId;
        await db.SaveChangesAsync();
        var releaseCommands = new ReleaseCommands(module, Substitute.For<IModuleFiles>(), Substitute.For<IModuleNotifications>());
        var blockedPublication = await releaseCommands.Publish(pendingDraftId, 1, 1000, 1000);
        Assert.Equal(FanSubRejections.TeamNotEligibleForSubmission,
            Assert.IsType<VersionedSaveResult.Rejected>(blockedPublication).Reason);

        var editorRelease = AddRelease(unitId, "sv-SE", ReleaseStatus.Draft);
        Membership(editorRelease, 1, teamId);
        Membership(editorRelease, 1, emptyTeamId);
        Checklist("Translate first", false);
        Checklist("Translate second", true);
        Checklist("Proofread", true);
        Credit("Alice", "Translation", ReleaseCreditScope.Release);
        Credit("Bob", "Translation", ReleaseCreditScope.Work);
        Credit("Alice", "Editing", ReleaseCreditScope.Work);
        await db.SaveChangesAsync();
        var teamMatches = await queries.ListReleaseTeamMemberships(editorRelease, 1, Request(1, 1, " beta "));
        Assert.Equal(1, teamMatches.Total);
        Assert.Equal(emptyTeamId, Assert.Single(teamMatches.Results.GetOrElse([])).TeamId);
        Assert.Equal(teamId, Assert.Single((await queries.ListReleaseTeamMemberships(
            editorRelease, 1, Request(1, 10, "old"))).Results.GetOrElse([])).TeamId);
        Assert.Equal(0, (await queries.ListReleaseTeamMemberships(editorRelease, 2, Request(1, 10, "beta"))).Total);
        var checklistMatches = await queries.ListReleaseChecklistItems(editorRelease, 1,
            Request(1, 1, "TRANSLATE"), completed: Some(true));
        Assert.Equal(1, checklistMatches.Total);
        Assert.Equal("Translate second", Assert.Single(checklistMatches.Results.GetOrElse([])).Text);
        Assert.Equal("Translate first", Assert.Single((await queries.ListReleaseChecklistItems(editorRelease, 1,
            Request(1, 10, "TRANSLATE"), completed: Some(false))).Results.GetOrElse([])).Text);
        Assert.Equal(2, (await queries.ListReleaseChecklistItems(editorRelease, 1,
            Request(1, 1, "translate"))).PageCount);
        var progress = (await queries.GetReleaseChecklistProgress(editorRelease, 1)).ToNullable()!;
        Assert.Equal(3, progress.Total);
        Assert.Equal(2, progress.Completed);
        var creditMatches = await queries.ListReleaseCredits(editorRelease, 1,
            Request(1, 1, "ALICE"), creditScope: Some(ReleaseCreditScope.Work));
        Assert.Equal(1, creditMatches.Total);
        Assert.Equal("Editing", Assert.Single(creditMatches.Results.GetOrElse([])).Position);
        Assert.Equal("Translation", Assert.Single((await queries.ListReleaseCredits(editorRelease, 1,
            Request(1, 10, "alice"), creditScope: Some(ReleaseCreditScope.Release))).Results.GetOrElse([])).Position);
        var translatedCredits = await queries.ListReleaseCredits(editorRelease, 1, Request(2, 1, "translation"));
        Assert.Equal(2, translatedCredits.Total);
        Assert.Single(translatedCredits.Results.GetOrElse([]));

        var discardUnit = Guid.NewGuid();
        AddUnit(discardUnit, workId);
        var hiddenDraftId = AddRelease(hiddenUnitId, "sv-SE", ReleaseStatus.Draft);
        var revisionId = AddRelease(discardUnit, "en-US", ReleaseStatus.Published, description: "Published description");
        AddRelease(discardUnit, "en-US", ReleaseStatus.Draft, revisionId, 2, "Discarded description");
        Membership(revisionId, 1, emptyTeamId);
        Membership(revisionId, 2, emptyTeamId);
        var imageId = Guid.NewGuid();
        var page = new ReleasePage(imageId, "published.png", 1);
        Add(page, Guid.NewGuid());
        db.Entry(page).Property<Guid>("ReleaseId").CurrentValue = revisionId;
        db.Entry(page).Property<long>("ReleaseVersion").CurrentValue = 1;
        var publishedItem = new ReleaseChecklistItem("Published checklist", "en-US", true);
        Add(publishedItem, Guid.NewGuid());
        db.Entry(publishedItem).Property<Guid>("ReleaseId").CurrentValue = revisionId;
        db.Entry(publishedItem).Property<long>("ReleaseVersion").CurrentValue = 1;
        var publishedCredit = new ReleaseCredit("Published author", "Translation", ReleaseCreditScope.Release);
        Add(publishedCredit, Guid.NewGuid());
        db.Entry(publishedCredit).Property<Guid>("ReleaseId").CurrentValue = revisionId;
        db.Entry(publishedCredit).Property<long>("ReleaseVersion").CurrentValue = 1;
        db.Entry(publishedCredit).Property<Guid>("OwnerId").CurrentValue = revisionId;
        db.Entry(publishedCredit).Property<string>("OwnerScope").CurrentValue = ReleaseCreditScope.Release.ToString();
        var archiveId = Guid.NewGuid();
        Add(new ReleaseArchiveRecord(archiveId, "{}"), revisionId);
        var submissionId = Guid.NewGuid();
        var submission = new FanSubReleaseSubmission(Guid.NewGuid(), FanSubReleaseSubmissionStatus.Pending);
        Add(submission, submissionId);
        db.Entry(submission).Property<Guid>("ReleaseId").CurrentValue = revisionId;
        db.Entry(submission).Property<long>("ReleaseVersion").CurrentValue = 2;
        db.Entry(submission).Property<Guid>("SubmitterTeamId").CurrentValue = emptyTeamId;
        await db.SaveChangesAsync();
        foreach (var (id, version) in new[] { (Guid.Empty, 1L), (revisionId, 0L), (revisionId, long.MaxValue) })
        {
            Assert.Equal(FanSubRejections.ReleaseFrozen,
                Assert.IsType<VersionedSaveResult.Rejected>(await releaseCommands.Discard(id, version)).Reason);
        }
        Assert.IsType<VersionedSaveResult.NotFound>(await releaseCommands.Discard(Guid.NewGuid(), 1));
        Assert.IsType<VersionedSaveResult.NotFound>(await releaseCommands.Discard(hiddenDraftId, 1));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await releaseCommands.Discard(revisionId, 1));
        Assert.IsType<VersionedSaveResult.Saved>(await releaseCommands.Discard(revisionId, 2));
        Assert.IsType<VersionedSaveResult.VersionConflict>(await releaseCommands.Discard(revisionId, 2));
        Assert.IsType<VersionedSaveResult.Rejected>(await releaseCommands.Discard(revisionId, 3));
        var restoredRelease = (await queries.FindRelease(revisionId)).ToNullable()!;
        Assert.Equal(3, restoredRelease.Version);
        Assert.Equal(ReleaseStatus.Published, restoredRelease.Status);
        Assert.Equal("Published description", restoredRelease.Description);
        Assert.Equal(ReleaseStatus.Published, Assert.Single((await queries.ListReleases(
            Request(1, 10), Some(discardUnit))).Results.GetOrElse([])).Status);
        Assert.Equal(1, (await queries.FindPublishedReleaseArchiveForRelease(revisionId)).ToNullable()!.ReleaseVersion);
        Assert.Equal(archiveId, (await queries.FindPublishedReleaseArchiveForRelease(revisionId)).ToNullable()!.FileId);
        var pageQueries = new FanSubReleasePageQueries(module);
        Assert.Equal(imageId, Assert.Single((await pageQueries.FindPublishedRelease(revisionId)).ToNullable()!.Pages).ImageId);
        Assert.True((await pageQueries.ListDraft(revisionId, 2)).IsNone());
        var submissionQueries = new FanSubReleaseSubmissionQueries(module);
        Assert.False((await submissionQueries.Find(submissionId)).ToNullable()!.IsCurrentDraft);
        var staleReview = await submissionCommands.Review(submissionId, 1, Guid.NewGuid(),
            FanSubReleaseSubmissionStatus.Approved, None);
        Assert.Equal(FanSubRejections.ReleaseSubmissionStale,
            Assert.IsType<VersionedSaveResult.Rejected>(staleReview).Reason);
        var revised = Assert.IsType<VersionedSaveResult.Saved>(await releaseCommands.Update(
            revisionId, 3, new ReleaseDraft(discardUnit, "en-US", "New revision")));
        Assert.Equal(4, revised.Id.Version);
        Assert.Equal(imageId, Assert.Single((await pageQueries.ListDraft(revisionId, 4)).ToNullable()!).ImageId);
        Assert.Equal("Published checklist", Assert.Single((await queries.ListReleaseChecklistItems(
            revisionId, 4, Request(1, 10))).Results.GetOrElse([])).Text);
        Assert.Equal(emptyTeamId, Assert.Single((await queries.ListReleaseTeamMemberships(
            revisionId, 4, Request(1, 10))).Results.GetOrElse([])).TeamId);
        Assert.Equal("Published author", Assert.Single((await queries.ListReleaseCredits(
            revisionId, 4, Request(1, 10))).Results.GetOrElse([])).PersonName);

        var standaloneUnit = Guid.NewGuid();
        AddUnit(standaloneUnit, workId);
        var standaloneId = AddRelease(standaloneUnit, "hu-HU", ReleaseStatus.Draft);
        Membership(standaloneId, 1, emptyTeamId);
        var standaloneSubmissionId = Guid.NewGuid();
        var standaloneSubmission = new FanSubReleaseSubmission(Guid.NewGuid(), FanSubReleaseSubmissionStatus.Pending);
        Add(standaloneSubmission, standaloneSubmissionId);
        db.Entry(standaloneSubmission).Property<Guid>("ReleaseId").CurrentValue = standaloneId;
        db.Entry(standaloneSubmission).Property<long>("ReleaseVersion").CurrentValue = 1;
        db.Entry(standaloneSubmission).Property<Guid>("SubmitterTeamId").CurrentValue = emptyTeamId;
        await db.SaveChangesAsync();
        await using (await DatabaseTransactions.BeginSerializable(module))
        {
            Assert.IsType<VersionedSaveResult.Saved>(await releaseCommands.Discard(standaloneId, 1));
        }
        db.ChangeTracker.Clear();
        Assert.Equal(ReleaseStatus.Draft, (await queries.FindRelease(standaloneId)).ToNullable()!.Status);
        Assert.IsType<VersionedSaveResult.Saved>(await releaseCommands.Discard(standaloneId, 1));
        Assert.True((await queries.FindRelease(standaloneId)).IsNone());
        Assert.False((await submissionQueries.Find(standaloneSubmissionId)).ToNullable()!.IsCurrentDraft);
        var staleStandaloneReview = await submissionCommands.Review(standaloneSubmissionId, 1, Guid.NewGuid(),
            FanSubReleaseSubmissionStatus.Approved, None);
        Assert.Equal(FanSubRejections.ReleaseSubmissionStale,
            Assert.IsType<VersionedSaveResult.Rejected>(staleStandaloneReview).Reason);
        Assert.Equal(0, (await queries.ListReleases(Request(1, 10), Some(standaloneUnit))).Total);
        var replacement = Assert.IsType<VersionedSaveResult.Saved>(await releaseCommands.Create(
            new ReleaseDraft(standaloneUnit, "hu-HU", "Replacement")));
        Assert.NotEqual(standaloneId, replacement.Id.Key);

        void Checklist(string text, bool completed)
        {
            var item = new ReleaseChecklistItem(text, "en-US", completed);
            Add(item, Guid.NewGuid());
            db.Entry(item).Property<Guid>("ReleaseId").CurrentValue = editorRelease;
            db.Entry(item).Property<long>("ReleaseVersion").CurrentValue = 1;
        }
        void Credit(string name, string position, ReleaseCreditScope scope)
        {
            var credit = new ReleaseCredit(name, position, scope);
            Add(credit, Guid.NewGuid());
            db.Entry(credit).Property<Guid>("ReleaseId").CurrentValue = editorRelease;
            db.Entry(credit).Property<long>("ReleaseVersion").CurrentValue = 1;
            db.Entry(credit).Property<Guid>("OwnerId").CurrentValue = scope == ReleaseCreditScope.Work ? workId : editorRelease;
            db.Entry(credit).Property<string>("OwnerScope").CurrentValue = scope.ToString();
        }
        void Add<TEntity>(TEntity entity, Guid id, long version = 1) where TEntity : class
        {
            db.Set<TEntity>().Add(entity);
            db.Entry(entity).StampVersionedKey(id, version);
        }
        void Registration(Guid id, long version, Guid team, FanSubTeamRegistrationStatus status)
        {
            var registration = new FanSubTeamRegistrationRequest(Guid.NewGuid(), status);
            Add(registration, id, version);
            db.Entry(registration).Property<Guid>("TeamId").CurrentValue = team;
            db.Entry(registration).Property<long>("TeamVersion").CurrentValue = 1;
        }
        void AddWork(Guid id)
        {
            var work = new Work("Work", "", WorkKind.Manga);
            Add(work, id);
            db.Entry(work).Property<Guid>("IntellectualPropertyId").CurrentValue = propertyId;
        }
        void AddWorkTeamAssignment(Guid id, Guid parentWork, Guid team)
        {
            var assignment = new WorkTeamAssignment();
            Add(assignment, id);
            db.Entry(assignment).Property<Guid>("WorkId").CurrentValue = parentWork;
            db.Entry(assignment).Property<Guid>("TeamId").CurrentValue = team;
        }
        void AddUnit(Guid id, Guid parent)
        {
            var unit = new WorkUnit("Chapter", 1);
            Add(unit, id);
            db.Entry(unit).Property<Guid>("WorkId").CurrentValue = parent;
        }
        Guid AddRelease(Guid parent, string language, ReleaseStatus status, Guid? key = null, long version = 1,
            string description = "")
        {
            var id = key ?? Guid.NewGuid();
            var release = new Release(language, status, description);
            Add(release, id, version);
            db.Entry(release).Property<Guid>("WorkUnitId").CurrentValue = parent;
            return id;
        }
        Guid Membership(Guid releaseId, long releaseVersion, Guid participatingTeamId, long teamVersion = 1)
        {
            var id = Guid.NewGuid();
            var membership = new ReleaseTeamMembership();
            Add(membership, id);
            db.Entry(membership).Property<Guid>("ReleaseId").CurrentValue = releaseId;
            db.Entry(membership).Property<long>("ReleaseVersion").CurrentValue = releaseVersion;
            db.Entry(membership).Property<Guid>("TeamId").CurrentValue = participatingTeamId;
            db.Entry(membership).Property<long>("TeamVersion").CurrentValue = teamVersion;
            return id;
        }
        void GenreAssignment(Guid genre, Guid work)
        {
            var assignment = new WorkGenre();
            Add(assignment, Guid.NewGuid());
            db.Entry(assignment).Property<Guid>("WorkId").CurrentValue = work;
            db.Entry(assignment).Property<Guid>("GenreId").CurrentValue = genre;
        }
    }

    private static ListRequest Request(int page, int size, string search = "") =>
        new(new Flipper(page, size), search.ToOption(), None);
}
