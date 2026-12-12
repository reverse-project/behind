using Behind.Accounting.Database;
using Behind.Accounting.Database.Postgres;
using Behind.Accounting.Database.Sqlite;
using Behind.Accounting.Domain;
using Behind.Accounting.WebApi;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Database.Raw;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Postgres;
using Behind.Core.Database.Sqlite;
using Behind.Core.Domain;
using Behind.Forum.WebApi;
using Behind.Quotes.WebApi;
using Behind.Sport.WebApi;
using Behind.Web.Database.Postgres;
using Behind.Web.Database.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using System.Security.Claims;
using Testcontainers.PostgreSql;

namespace Behind.Tests.Accounting;

public sealed class AccountingPersistenceTests
{
    private static readonly ModuleCatalog Catalog =
        ModuleCatalog.Create([AccountingWebModule.Descriptor, ForumModule.Descriptor,
            QuotesModule.Descriptor, SportModule.Descriptor]).GetOrElse(ModuleCatalog.Empty);

    [Fact]
    public async Task SqliteMigrationsAndFlattenedContextPersistSpacesAndAssignments()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using (var core = new CoreContextSqlite(new DbContextOptionsBuilder<CoreContextSqlite>()
            .UseSqlite(connection).Options))
        {
            await core.Database.MigrateAsync();
            core.Users.Add(new HumanUser("Existing", [new Email("existing@example.test")], None));
            await core.SaveChangesAsync();
        }
        await using (var module = new AccountingContextSqlite(new DbContextOptionsBuilder<AccountingContextSqlite>()
            .UseSqlite(connection, provider => provider.MigrationsHistoryTable(AccountingWebModule.Descriptor.MigrationsHistoryTable))
            .Options))
        {
            await module.Database.MigrateAsync();
            await module.Database.MigrateAsync();
            Assert.False(module.Database.HasPendingModelChanges());
        }

        await using var database = new WebContextSqlite(new DbContextOptionsBuilder<WebContextSqlite>()
            .UseSqlite(connection).AddInterceptors(Auditing()).Options, Catalog);
        await VerifyPersistence(database, database);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresMigrationsAndFlattenedContextPersistSpacesAndAssignments()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"] ?? throw new InvalidOperationException("Postgres:Image is required.");
        await using var postgres = new PostgreSqlBuilder(image).Build();
        await postgres.StartAsync();
        var connectionString = postgres.GetConnectionString();

        await using (var core = new CoreContextPostgres(new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(connectionString).Options))
        {
            await core.Database.MigrateAsync();
            core.Users.Add(new HumanUser("Existing", [new Email("existing@example.test")], None));
            await core.SaveChangesAsync();
        }
        await using (var module = new AccountingContextPostgres(new DbContextOptionsBuilder<AccountingContextPostgres>()
            .UseNpgsql(connectionString, provider => provider.MigrationsHistoryTable(AccountingWebModule.Descriptor.MigrationsHistoryTable))
            .Options))
        {
            await module.Database.MigrateAsync();
            await module.Database.MigrateAsync();
            Assert.False(module.Database.HasPendingModelChanges());
        }

        await using var database = new WebContextPostgres(new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(connectionString).AddInterceptors(Auditing()).Options, Catalog);
        await VerifyPersistence(database, database);
        await VerifyConcurrentUpdates(database, connectionString);
    }

    [Fact]
    public void AccountingEntitiesAreExcludedWhenModuleIsAbsent()
    {
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite("Data Source=:memory:").Options;
        var withoutAccounting = ModuleCatalog.Create([ForumModule.Descriptor,
            QuotesModule.Descriptor, SportModule.Descriptor]).GetOrElse(ModuleCatalog.Empty);
        using var absent = new WebContextSqlite(options, withoutAccounting);
        using var installed = new WebContextSqlite(options, Catalog);
        Assert.Null(absent.Model.FindEntityType(typeof(FamilySpaceRow)));
        Assert.Null(absent.Model.FindEntityType(typeof(FamilyPermissionRow)));
        Assert.NotNull(installed.Model.FindEntityType(typeof(FamilySpaceRow)));
        Assert.NotNull(installed.Model.FindEntityType(typeof(FamilyPermissionRow)));
    }

    private static async Task VerifyPersistence(AbstractCoreContext database, IAccountingContext context)
    {
        var store = new FamilySpaceStore(context);
        Assert.True(await database.Users.AnyAsync(user => user.DisplayName == "Existing"));
        var owner = Guid.NewGuid();
        var member = Guid.NewGuid();
        var first = await store.CreateSpace(new FamilySpace(owner, "Personal"));
        var second = await store.CreateSpace(new FamilySpace(owner, "Family"));
        Assert.Equal(first, await store.FindSpace(first.Id.Key));
        Assert.Null(await store.FindSpace(Guid.NewGuid()));

        var assignment = first.AddMember(owner, member, FamilyPermissions.ViewExpenses);
        Assert.Equal(MembershipSaveResult.Saved, await store.SaveMembership(assignment));
        var observed = Assert.IsType<FamilyMembership>(await store.FindMembership(first.Id.Key, member));
        Assert.Equal(1, observed.Id.Version);
        Assert.Equal(FamilyPermissions.ViewExpenses, observed.Permissions);
        Assert.Null(await store.FindMembership(second.Id.Key, member));
        Assert.Equal(MembershipSaveResult.VersionConflict,
            await store.SaveMembership(first.AddMember(owner, member, FamilyPermissions.CreateExpenses)));

        var change = first.ChangeMemberPermissions(owner, observed, FamilyPermissions.CreateExpenses);
        Assert.Equal(MembershipSaveResult.Saved, await store.SaveMembership(change));
        Assert.Equal(MembershipSaveResult.VersionConflict,
            await store.SaveMembership(first.ChangeMemberPermissions(owner, observed, FamilyPermissions.None)));
        var saved = Assert.IsType<FamilyMembership>(await store.FindMembership(first.Id.Key, member));
        Assert.Equal(2, saved.Id.Version);
        Assert.Equal(FamilyPermissions.CreateExpenses, saved.Permissions);
        Assert.Equal(2, await context.FamilyPermissions.CountAsync());

        var http = new DefaultHttpContext();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(http).Returns(Task.FromResult<Guid?>(member));
        var grants = Substitute.For<IAuthorizationService>();
        grants.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(Task.FromResult(AuthorizationResult.Success()));
        var relationships = Substitute.For<IModuleFamilyRelationships>();
        var linked = true;
        relationships.IsActiveMember(owner, member, Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromResult(linked));
        var authorization = new AccountingAuthorization(identity, grants,
            new ModuleAvailability(new ConfigurationManager()), relationships);
        Assert.True(await authorization.CanCreateExpense(http, first, saved));
        linked = false;
        Assert.False(await authorization.CanCreateExpense(http, first, saved));
        linked = true;
        Assert.True(await authorization.CanCreateExpense(http, first,
            (await store.FindMembership(first.Id.Key, member))!));

        var missingSpace = new FamilySpace(owner, "Unsaved");
        Assert.Equal(MembershipSaveResult.SpaceNotFound,
            await store.SaveMembership(missingSpace.AddMember(owner, member)));

        var duplicate = new FamilyPermissionRow(first.Id.Key, member, FamilyPermissions.None);
        context.FamilyPermissions.Add(duplicate);
        database.Entry(duplicate).StampVersionedKey(Guid.NewGuid(), 1);
        await Assert.ThrowsAsync<DbUpdateException>(() => database.SaveChangesAsync());
        database.ChangeTracker.Clear();

        var audit = await database.AuditLogEntries.Where(entry => entry.EntityName == nameof(FamilyPermissionRow))
            .ToListAsync();
        Assert.Equal(2, audit.Count);
        Assert.All(audit, entry => Assert.IsType<AuditLogEntry.Created>(entry.Action));
        var labels = await new AccountingAuditLabelSource(context).LabelsAsync([first.Id.Key, saved.Id.Key]);
        Assert.Contains(labels, label => label.Id == first.Id.Key && label.Label == "Accounting space");
        Assert.Contains(labels, label => label.Id == saved.Id.Key && label.Label == "Accounting permission assignment");
        foreach (var tableName in new[] { "AccountingFamilySpaces", "AccountingFamilyPermissions" })
        {
            var table = Assert.Single(database.RawTables, row => row.Name == tableName);
            Assert.True(database.IsReadOnly(table));
            Assert.All(table.Columns.Where(column => !column.IsKey), column => Assert.True(column.IsSensitive));
        }
    }

    private static AuditSaveChangesInterceptor Auditing() =>
        new(() => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System);

    private static async Task VerifyConcurrentUpdates(WebContextPostgres seed, string connectionString)
    {
        var store = new FamilySpaceStore(seed);
        var owner = Guid.NewGuid();
        var space = await store.CreateSpace(new FamilySpace(owner, "Race"));
        var member = Guid.NewGuid();
        Assert.Equal(MembershipSaveResult.Saved,
            await store.SaveMembership(space.AddMember(owner, member, FamilyPermissions.ViewExpenses)));
        var observed = (await store.FindMembership(space.Id.Key, member))!;
        var barrier = new ConcurrentInsertBarrier();
        var options = new DbContextOptionsBuilder<WebContextPostgres>().UseNpgsql(connectionString)
            .AddInterceptors(barrier, Auditing()).Options;

        async Task<MembershipSaveResult> Update(FamilyPermissions permissions)
        {
            await using var context = new WebContextPostgres(options, Catalog);
            return await new FamilySpaceStore(context).SaveMembership(
                space.ChangeMemberPermissions(owner, observed, permissions));
        }

        var results = await Task.WhenAll(Update(FamilyPermissions.CreateExpenses), Update(FamilyPermissions.None))
            .WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Single(results, result => result == MembershipSaveResult.Saved);
        Assert.Single(results, result => result == MembershipSaveResult.VersionConflict);
        Assert.Equal(2, (await store.FindMembership(space.Id.Key, member))!.Id.Version);
    }

    private sealed class ConcurrentInsertBarrier : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _bothReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<FamilyPermissionRow>()
                .Any(entry => entry.State == EntityState.Added))
            {
                if (Interlocked.Increment(ref _arrived) == 2)
                {
                    _bothReady.SetResult();
                }

                await _bothReady.Task.WaitAsync(cancellationToken);
            }

            return result;
        }
    }
}
