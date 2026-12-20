using Behind.Contact.WebApi;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Postgres;
using Behind.Forum.WebApi;
using Behind.Quotes.WebApi;
using Behind.Sport.WebApi;
using Behind.Web.Database.Postgres;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;

namespace Behind.Tests.CoreDatabase;

[Trait("Category", "Integration")]
public sealed class ContentRestrictionStorePostgresIntegrationTests
{
    [Fact]
    public async Task CopiesDirectRestrictionsInsideFlattenedTransaction()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image)
            .WithLabel("behind.test", "content-restriction-store").Build();
        await postgres.StartAsync();
        var catalog = ModuleCatalog.Create([
            ContactModule.Descriptor, ForumModule.Descriptor, QuotesModule.Descriptor, SportModule.Descriptor
        ]).GetOrElse(ModuleCatalog.Empty);
        var options = new DbContextOptionsBuilder<WebContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString())
            .AddInterceptors(new AuditSaveChangesInterceptor(
                () => new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System)).Options;
        await using var context = new WebContextPostgres(options, catalog);
        await context.Database.EnsureCreatedAsync();
        await using (var versions = new VersioningContextPostgres(
                         new DbContextOptionsBuilder<VersioningContextPostgres>()
                             .UseNpgsql(postgres.GetConnectionString(), provider =>
                                 provider.MigrationsHistoryTable(VersioningContextPostgres.MigrationsHistoryTable)).Options))
        {
            await versions.Database.MigrateAsync();
        }

        await ContentRestrictionStoreTestCases.Run(context, AuditActor.Anonymous);
    }
}
