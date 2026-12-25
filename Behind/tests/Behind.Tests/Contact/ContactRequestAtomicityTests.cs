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
        await using var postgres = PostgresTestContainer.Builder(image).WithLabel("behind.test", "contact-atomicity").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<WebContextPostgres>().UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var context = new WebContextPostgres(options, Catalog);
        await context.Database.EnsureCreatedAsync();
        await VerifyAtomicity(context, context);
    }

    [Fact]
    public async Task FormUpdatePersistsLocaleAndRejectsStaleVersionsOnSqlite()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection).Options;
        await using var context = new WebContextSqlite(options, Catalog);
        await context.Database.EnsureCreatedAsync();
        await VerifyFormUpdateLocale(context, context);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task FormUpdatePersistsLocaleAndRejectsStaleVersionsOnPostgres()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"] ?? throw new InvalidOperationException("Postgres:Image is required.");
        await using var postgres = PostgresTestContainer.Builder(image).WithLabel("behind.test", "contact-form-locale").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<WebContextPostgres>().UseNpgsql(postgres.GetConnectionString()).Options;
        await using var context = new WebContextPostgres(options, Catalog);
        await context.Database.EnsureCreatedAsync();
        await VerifyFormUpdateLocale(context, context);
    }

    [Fact]
    public async Task RequestVersionsPreserveFormAndReadStateOnSqlite()
    {
        await using var connection = new SqliteConnection("DataSource=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection).Options;
        await using var context = new WebContextSqlite(options, Catalog);
        await context.Database.EnsureCreatedAsync();
        await VerifyRequestVersions(context);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task RequestVersionsPreserveFormAndReadStateOnPostgres()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"] ?? throw new InvalidOperationException("Postgres:Image is required.");
        await using var postgres = PostgresTestContainer.Builder(image).WithLabel("behind.test", "contact-request-versions").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<WebContextPostgres>().UseNpgsql(postgres.GetConnectionString()).Options;
        await using var context = new WebContextPostgres(options, Catalog);
        await context.Database.EnsureCreatedAsync();
        await VerifyRequestVersions(context);
    }

    private static async Task VerifyRequestVersions(IContactContext contact)
    {
        var notifications = Substitute.For<IModuleNotifications>();
        var commands = new ContactRequestCommands(contact, notifications);
        var form = Guid.NewGuid();
        var firstReader = Guid.NewGuid();
        var secondReader = Guid.NewGuid();
        static ContactRequest Draft(string message) =>
            new("Help", "", "Visitor", "visitor@example.test", "Subject", message,
                ContactFieldValues.Empty, ContactDeliveryStatus.NotRequested);

        var created = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(form, Draft("Initial"), firstReader));
        await commands.SaveExpected(created.Id.Key, 1, Draft("Preserved"), secondReader, false, CancellationToken.None);
        await commands.SaveExpected(created.Id.Key, 2, Draft("Changed"), secondReader, true, CancellationToken.None);
        await commands.SaveExpected(created.Id.Key, 3, Draft("Unread"), null, true, CancellationToken.None);

        var versions = await contact.ContactRequests.OfKey(created.Id.Key)
            .OrderBy(row => EF.Property<long>(row, VersionedColumns.Version))
            .WithPersistenceDetails().ToListAsync();
        Assert.Equal(new long[] { 1, 2, 3, 4 }, versions.Select(row => row.Version));
        Assert.All(versions, row => Assert.Equal(form, row.FormId));
        Assert.Equal(new Guid?[] { firstReader, firstReader, secondReader, null }, versions.Select(row => row.ReadBy));
        Assert.Equal(["Initial", "Preserved", "Changed", "Unread"], versions.Select(row => row.Entity.Message));
        await notifications.Received(1).Raise(Arg.Any<ModuleNotification>(), Arg.Any<CancellationToken>());
    }

    private static async Task VerifyFormUpdateLocale(AbstractCoreContext database, IContactContext contact)
    {
        var commands = new ContactFormCommands(contact);
        static ContactForm Draft(string name) =>
            new(name, "", "", ContactSubjectMode.FreeText, new ContactSubjects([]), new ContactFieldSchema([]));
        Assert.IsType<VersionedSaveResult.NotFound>(
            await commands.UpdateExpected(Guid.NewGuid(), 1, Draft("Missing"), CancellationToken.None));
        var created = Assert.IsType<VersionedSaveResult.Saved>(await commands.Create(Draft("Original")));
        var locales = Assert.IsAssignableFrom<IContentLocaleStore>(database);
        locales.ContentLocaleSpecified = true;
        locales.SelectedContentLocale = Some("hu-HU");

        var updated = Assert.IsType<VersionedSaveResult.Saved>(
            await commands.UpdateExpected(created.Id.Key, 1, Draft("Updated"), CancellationToken.None));

        Assert.Equal(2, updated.Id.Version);
        Assert.Equal(Some("hu-HU"), await locales.FindContentLocale(nameof(ContactForm), created.Id.Key, CancellationToken.None));
        Assert.IsType<VersionedSaveResult.VersionConflict>(
            await commands.UpdateExpected(created.Id.Key, 1, Draft("Stale"), CancellationToken.None));
        Assert.Equal(2, await contact.ContactForms.LatestVersionAsync(created.Id.Key, CancellationToken.None));
        Assert.Equal(Some("hu-HU"), await locales.FindContentLocale(nameof(ContactForm), created.Id.Key, CancellationToken.None));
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
