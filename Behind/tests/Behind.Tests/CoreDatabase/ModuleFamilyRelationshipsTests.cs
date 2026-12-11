using Behind.Accounting.Domain;
using Behind.Accounting.WebApi;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.Database.Postgres;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using System.Security.Claims;
using Testcontainers.PostgreSql;

namespace Behind.Tests.CoreDatabase;

public class ModuleFamilyRelationshipsTests
{
    [Fact]
    public async Task SqliteChecksLiveDirectRelationships()
    {
        using var factory = new TestDbContextFactory();
        await using var database = factory.CreateContext();
        await VerifyRelationships(database);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task PostgresChecksLiveDirectRelationships()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"] ?? throw new InvalidOperationException("Postgres:Image is required.");
        await using var postgres = new PostgreSqlBuilder(image).Build();
        await postgres.StartAsync();
        await using var database = new CoreContextPostgres(
            new DbContextOptionsBuilder<CoreContextPostgres>().UseNpgsql(postgres.GetConnectionString()).Options);
        await database.Database.MigrateAsync();
        await VerifyRelationships(database);
    }

    private static async Task VerifyRelationships(AbstractCoreContext database)
    {
        var first = new HumanUser("First", [new Email("first@example.test")], None);
        var second = new HumanUser("Second", [new Email("second@example.test")], None);
        var child = new HumanUser("Child", [new Email("child@example.test")], None);
        var adult = new HumanUser("Adult", [new Email("adult@example.test")], None);
        var individual = new HumanUser("Individual", [new Email("individual@example.test")], None);
        database.Users.Add(individual);
        database.Subaccounts.AddRange(
            new Subaccount(first, child, true),
            new Subaccount(second, child, true),
            new Subaccount(first, adult, false));
        await database.SaveChangesAsync();
        var firstId = database.GetKey(first);
        var secondId = database.GetKey(second);
        var childId = database.GetKey(child);
        var adultId = database.GetKey(adult);
        var individualId = database.GetKey(individual);
        var relationships = new ModuleFamilyRelationships(database);

        Assert.True(await relationships.IsActiveMember(firstId, firstId));
        Assert.True(await relationships.IsActiveMember(individualId, individualId));
        Assert.True(await relationships.IsActiveMember(firstId, childId));
        Assert.True(await relationships.IsActiveMember(secondId, childId));
        Assert.True(await relationships.IsActiveMember(firstId, adultId));
        Assert.False(await relationships.IsActiveMember(secondId, adultId));
        Assert.False(await relationships.IsActiveMember(childId, firstId));
        Assert.True(await relationships.IsActiveMember(childId, childId));
        Assert.False(await relationships.IsActiveMember(Guid.NewGuid(), Guid.NewGuid()));
        Assert.False(await relationships.IsActiveMember(Guid.Empty, childId));

        var firstSpace = new FamilySpace(firstId, "First");
        var secondSpace = new FamilySpace(secondId, "Second");
        var firstAssignment = firstSpace.AddMember(firstId, childId, FamilyPermissions.ViewExpenses);
        var secondAssignment = secondSpace.AddMember(secondId, childId, FamilyPermissions.ViewExpenses);
        var http = new DefaultHttpContext();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(http).Returns(Task.FromResult<Guid?>(childId));
        var grants = Substitute.For<IAuthorizationService>();
        grants.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(Task.FromResult(AuthorizationResult.Success()));
        var accounting = new AccountingAuthorization(identity, grants,
            new ModuleAvailability(new ConfigurationManager()), relationships);

        var personalSpace = new FamilySpace(individualId, "Personal");
        identity.UserId(http).Returns(Task.FromResult<Guid?>(individualId));
        Assert.True(await accounting.CanRead(http, personalSpace, None));
        Assert.True(await accounting.CanCreateExpense(http, personalSpace, None));
        Assert.True(await accounting.CanManageCategories(http, personalSpace, None));
        Assert.False(await accounting.CanGrantMemberPermissions(http, personalSpace, childId));

        var linkedPersonalSpace = new FamilySpace(childId, "Private");
        identity.UserId(http).Returns(Task.FromResult<Guid?>(childId));
        Assert.True(await accounting.CanRead(http, linkedPersonalSpace, None));
        Assert.True(await accounting.CanCreateExpense(http, linkedPersonalSpace, None));
        Assert.False(await accounting.CanGrantMemberPermissions(http, linkedPersonalSpace, firstId));
        Assert.True(await accounting.CanRead(http, firstSpace, firstAssignment));
        Assert.True(await accounting.CanRead(http, secondSpace, secondAssignment));
        var revoked = firstSpace.ChangeMemberPermissions(firstId, firstAssignment, FamilyPermissions.None);
        Assert.False(await accounting.CanRead(http, firstSpace, revoked));
        Assert.True(await accounting.CanRead(http, secondSpace, secondAssignment));

        var link = await database.ActiveSubaccounts().SingleAsync(row =>
            EF.Property<Guid>(row, "PrimaryUserId") == firstId && EF.Property<Guid>(row, "UserId") == childId);
        database.AppendSubaccountVersion(link, isActive: false);
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();

        Assert.False(await relationships.IsActiveMember(firstId, childId));
        Assert.True(await relationships.IsActiveMember(secondId, childId));
        Assert.False(await accounting.CanRead(http, firstSpace, firstAssignment));
        Assert.True(await accounting.CanRead(http, secondSpace, secondAssignment));

        var unlinked = await database.LatestSubaccounts().SingleAsync(row =>
            EF.Property<Guid>(row, "PrimaryUserId") == firstId && EF.Property<Guid>(row, "UserId") == childId);
        database.AppendSubaccountVersion(unlinked, isActive: true);
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();

        Assert.True(await accounting.CanRead(http, firstSpace, firstAssignment));
        Assert.False(await accounting.CanRead(http, firstSpace, revoked));

        database.AuditLogEntries.Add(new AuditLogEntry(nameof(User), childId.ToString(),
            new AuditLogEntry.Deleted(), DateTimeOffset.UtcNow));
        await database.SaveChangesAsync();
        Assert.False(await accounting.CanRead(http, firstSpace, firstAssignment));
        Assert.False(await accounting.CanRead(http, secondSpace, secondAssignment));
        Assert.False(await accounting.CanRead(http, linkedPersonalSpace, None));

        database.AuditLogEntries.Add(new AuditLogEntry(nameof(User), childId.ToString(),
            new AuditLogEntry.Restored(), DateTimeOffset.UtcNow));
        database.AuditLogEntries.Add(new AuditLogEntry(nameof(User), firstId.ToString(),
            new AuditLogEntry.Deleted(), DateTimeOffset.UtcNow));
        await database.SaveChangesAsync();
        Assert.False(await accounting.CanRead(http, firstSpace, firstAssignment));
        Assert.True(await accounting.CanRead(http, secondSpace, secondAssignment));
    }
}
