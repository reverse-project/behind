using System.Text.Json;
using Behind.Core.Common.Configuration;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Postgres;
using Behind.Core.WebApi.Auditing;
using Behind.Core.WebApi.Endpoints;
using Behind.Core.WebApi.Settings;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Testcontainers.PostgreSql;

namespace Behind.Tests.CoreWebApi.Auditing;

[Trait("Category", "Integration")]
public sealed class SettingsAuditPostgresIntegrationTests
{
    [Fact]
    public async Task SettingsChangePersistsFieldNamesWithoutValues()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        await using var postgres = new PostgreSqlBuilder(configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres image required.")).Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<CoreContextPostgres>()
            .UseNpgsql(postgres.GetConnectionString()).Options;
        await using var database = new CoreContextPostgres(options);
        await database.Database.MigrateAsync();
        await using var versioning = new VersioningContextPostgres(
            new DbContextOptionsBuilder<VersioningContextPostgres>().UseNpgsql(postgres.GetConnectionString(),
                provider => provider.MigrationsHistoryTable(VersioningContextPostgres.MigrationsHistoryTable)).Options);
        await versioning.Database.MigrateAsync();

        var directory = Path.Combine(Environment.CurrentDirectory, ".settings-audit-postgres-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(directory, "backend.json"), """{"Backend":{"Comments":{"News":true}}}""");
            var catalog = ConfigurationFileCatalog.For(directory);
            var security = Options.Create(new SecurityConfiguration(false, None, None, None));
            var request = new SettingsUpdateRequest(new Dictionary<string, JsonElement>
            {
                ["Backend:Comments:News"] = JsonDocument.Parse("false").RootElement.Clone()
            });
            var filter = new SettingsAuditFilter(catalog, security, database,
                new FixedAuditActorProvider(AuditActor.Anonymous), TimeProvider.System);
            var http = new DefaultHttpContext();
            http.Request.RouteValues["file"] = "backend.json";
            var result = await filter.InvokeAsync(new DefaultEndpointFilterInvocationContext(http, request),
                async _ => await SettingsEndpoints.Update("backend.json", request, catalog, TestLocales.Embedded,
                    security, NullLogger<SettingsEndpoints>.Instance, default));
            Assert.IsType<NoContent>(result);

            await using var verify = new CoreContextPostgres(options);
            var row = await verify.AuditLogEntries.AsNoTracking().SingleAsync(
                item => item.EntityName == SettingsAuditFilter.EntityName);
            Assert.Equal("backend.json", row.EntityKey);
            var difference = Assert.Single(Assert.IsType<AuditLogEntry.Updated>(row.Action).Differences);
            Assert.Equal("Backend:Comments:News", difference.PropertyName);
            Assert.Null(difference.OldValue);
            Assert.Null(difference.NewValue);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
