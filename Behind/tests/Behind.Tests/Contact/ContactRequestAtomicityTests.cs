using System.Data;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Contact.Database;
using Behind.Contact.Database.Commands;
using Behind.Contact.Domain;
using Behind.Contact.WebApi;
using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Forum.WebApi;
using Behind.Quotes.WebApi;
using Behind.Sport.WebApi;
using Behind.Web.Database.Postgres;
using Behind.Web.Database.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;

namespace Behind.Tests.Contact;

public sealed class ContactRequestAtomicityTests
{
    private static readonly ModuleCatalog Catalog = ModuleCatalog.Create(
        [ContactModule.Descriptor, ForumModule.Descriptor, QuotesModule.Descriptor, SportModule.Descriptor])
        .GetOrElse(ModuleCatalog.Empty);

    [Fact]
    public async Task CreateIsAtomicOnSqlite()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection)
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var context = new WebContextSqlite(options, Catalog);
        await context.Database.EnsureCreatedAsync();
        await VerifyAtomicity(context, context);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task CreateIsAtomicOnPostgres()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"] ?? throw new InvalidOperationException("Postgres:Image is required.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "contact-atomicity").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<WebContextPostgres>().UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var context = new WebContextPostgres(options, Catalog);
        await context.Database.EnsureCreatedAsync();
        await VerifyAtomicity(context, context);
    }

    private static async Task VerifyAtomicity(AbstractCoreContext database, IContactContext contact)
    {
        var notifications = Substitute.For<IModuleNotifications>();
        var store = new NotificationStore(database);
        var fail = false;
        notifications.Raise(Arg.Any<ModuleNotification>(), Arg.Any<CancellationToken>())
            .Returns(async call =>
            {
                Assert.Equal(IsolationLevel.Serializable, database.Database.CurrentTransaction!.GetDbTransaction().IsolationLevel);
                var id = await store.Raise(call.Arg<ModuleNotification>(), call.Arg<CancellationToken>());
                if (fail)
                {
                    throw new InvalidOperationException("notification failure");
                }
                return id;
            });
        var commands = new ContactRequestCommands(contact, notifications);
        var form = Guid.NewGuid();

        static ContactRequest Draft(string name) =>
            new("Help", "", name, "visitor@example.test", "Subject", "Message",
                ContactFieldValues.Empty, ContactDeliveryStatus.NotRequested);

        async Task AssertCounts(int count)
        {
            Assert.Equal(count, await contact.ContactRequests.AsNoTracking().CountAsync());
            Assert.Equal(count, await database.Notifications.AsNoTracking().CountAsync());
            Assert.Equal(count, await database.AuditLogEntries.AsNoTracking().CountAsync(
                entry => entry.EntityName == nameof(ContactRequest)));
            Assert.Equal(count, await database.AuditLogEntries.AsNoTracking().CountAsync(
                entry => entry.EntityName == nameof(Behind.Core.Domain.Notification)));
        }

        Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(form, Draft("success")));
        await AssertCounts(1);
        fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => commands.Create(form, Draft("failure")));
        await AssertCounts(1);

        await using (var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            var forms = new ContactFormCommands(contact);
            Assert.IsType<VersionedSaveResult.Saved>(await forms.Create(
                new ContactForm("Unrelated", "", "", ContactSubjectMode.FreeText, new ContactSubjects([]), new ContactFieldSchema([]))));
            await Assert.ThrowsAsync<InvalidOperationException>(() => commands.Create(form, Draft("ambient failure")));
            await AssertCounts(1);
            Assert.Same(transaction, database.Database.CurrentTransaction);
            await transaction.CommitAsync();
        }
        Assert.Equal(1, await contact.ContactForms.AsNoTracking().CountAsync());

        fail = false;
        await using (var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(form, Draft("ambient success")));
            await AssertCounts(2);
            await transaction.RollbackAsync();
        }
        database.ChangeTracker.Clear();
        await AssertCounts(1);

        await using (var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            Assert.IsType<VersionedSaveResult.VersionConflict>(await commands.Create(form, Draft(null!)));
            Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(form, Draft("after conflict")));
            await transaction.CommitAsync();
        }
        await AssertCounts(2);
    }
}
