using System.Text.Json;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Contact.Database;
using Behind.Core.Database;
using Behind.Core.WebApi.Layouts;
using Behind.FanSub.Database;
using Behind.Forum.Database;
using Behind.Sites.BehindDotHu;
using Behind.Sites.BehindDotHu.Database.Migrator;
using Behind.Sites.BehindDotHu.Database.Postgres;
using Behind.Sites.BehindDotHu.Database.Sqlite;
using Behind.Sites.BehindDotHu.Tools;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Testcontainers.PostgreSql;

namespace Behind.Tests.Sites;

public sealed class BehindDotHuSiteTests
{
    [Fact]
    public async Task DefaultHomeUsesLiveWidgetsWithoutChangingOtherRoutes()
    {
        using var configuration = new TemporarySiteConfiguration("behinddothu");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = configuration.ConfigDirectory });
        await using var app = builder.AddBehindDotHu().Build();
        var layouts = app.Services.GetRequiredService<ILayoutService>();
        var result = await layouts.Read(CancellationToken.None);
        Assert.True(result.IsValid(app.Services.GetRequiredService<ModuleCatalog>()));
        var home = Assert.Single(result.Assignments, assignment => assignment.Route == "#/");
        var widgets = Assert.Single(result.Layouts, layout => layout.Id == home.Layout)
            .Sections.SelectMany(section => section.Widgets).ToArray();
        Assert.Contains(widgets, widget => widget.Type == "core.news");
        Assert.Contains(widgets, widget => widget.Type == "fansub.header");
        Assert.Contains(widgets, widget => widget.Type == "fansub.releases");
        Assert.Contains(widgets, widget => widget.Type == "core.chat");
        Assert.Contains(widgets, widget => widget.Type == "core.content");
        Assert.NotEqual(home.Layout, result.DefaultLayout);
        Assert.False(File.Exists(Path.Combine(configuration.DataDirectory, "layouts.json")));
    }

    [Fact]
    public async Task SavedLayoutsRemainEditableAndOverrideTheSiteDefault()
    {
        using var configuration = new TemporarySiteConfiguration("behinddothu");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = configuration.ConfigDirectory });
        await using var app = builder.AddBehindDotHu().Build();
        var layouts = app.Services.GetRequiredService<ILayoutService>();
        var current = await layouts.Read(CancellationToken.None);
        var home = Assert.Single(current.Layouts, layout => layout.Id == "behind-home");
        var edited = current with
        {
            Layouts = current.Layouts.Select(layout => layout.Id == home.Id ? layout with { Name = "My home" } : layout).ToArray()
        };
        var saved = await layouts.Save(edited, false, CancellationToken.None);
        Assert.True(saved.Error.Match(() => true, _ => false));
        var persisted = await layouts.Read(CancellationToken.None);
        Assert.Equal(1, persisted.Revision);
        Assert.Equal("My home", Assert.Single(persisted.Layouts, layout => layout.Id == home.Id).Name);
    }

    [Fact]
    public async Task ExistingLayoutIsNotReplacedByTheSiteDefault()
    {
        using var configuration = new TemporarySiteConfiguration("behinddothu");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = configuration.ConfigDirectory });
        await using var app = builder.AddBehindDotHu().Build();
        var layouts = app.Services.GetRequiredService<ILayoutService>();
        var existing = new LayoutConfiguration();
        var saved = await layouts.Save(existing, false, CancellationToken.None);
        Assert.True(saved.Error.Match(() => true, _ => false));
        var persisted = await layouts.Read(CancellationToken.None);
        Assert.Empty(persisted.Assignments);
        Assert.Single(persisted.Layouts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HostUsesTheSiteCatalogAndSharedModuleContext(bool postgres)
    {
        using var configuration = new TemporarySiteConfiguration("behinddothu");
        if (postgres)
        {
            configuration.Write("database.json", JsonSerializer.Serialize(new
            {
                ConnectionStrings = new { DefaultConnection = "Host=localhost;Database=behinddothu;Username=test;Password=test" },
                Database = new { Provider = "Postgres", Key = "DefaultConnection" }
            }));
        }

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = configuration.ConfigDirectory });
        await using var app = builder.AddBehindDotHu().Build();
        app.UseBehindDotHu();
        await using var scope = app.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var catalog = services.GetRequiredService<ModuleCatalog>();
        Assert.Equal(BehindDotHuToolsModules.Catalog.Modules.Select(module => module.Key).Order(),
            catalog.Modules.Select(module => module.Key).Order());
        Assert.Contains(catalog.Modules, module => module.Key == "fansub" &&
            module.Routes.Any(route => route.Path == "#/fansub/reader/:releaseId"));
        Assert.Contains(catalog.Modules, module => module.Key == "forum");
        Assert.Contains(catalog.Modules, module => module.Key == "contact");
        var context = services.GetRequiredService<AbstractCoreContext>();
        if (postgres)
        {
            Assert.IsType<BehindDotHuContextPostgres>(context);
        }
        else
        {
            Assert.IsType<BehindDotHuContextSqlite>(context);
        }

        Assert.Same(context, services.GetRequiredService<IFanSubContext>());
        Assert.Same(context, services.GetRequiredService<IForumContext>());
        Assert.Same(context, services.GetRequiredService<IContactContext>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SqliteMigratesModulesAndPreservesExistingData(bool upgrade)
    {
        using var configuration = new TemporarySiteConfiguration("behinddothu");
        await VerifyMigrator(configuration, upgrade);
    }

    [Theory]
    [Trait("Category", "Integration")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostgresMigratesModulesAndPreservesExistingData(bool upgrade)
    {
        using var settings = new ConfigurationManager();
        settings.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = settings["Postgres:Image"] ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "behinddothu").Build();
        await postgres.StartAsync();
        using var configuration = new TemporarySiteConfiguration("behinddothu");
        configuration.Write("database.json", JsonSerializer.Serialize(new
        {
            ConnectionStrings = new { DefaultConnection = postgres.GetConnectionString() },
            Database = new { Provider = "Postgres", Key = "DefaultConnection" }
        }));
        await VerifyMigrator(configuration, upgrade);
    }

    private static async Task VerifyMigrator(TemporarySiteConfiguration configuration, bool upgrade)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = configuration.ConfigDirectory });
        using var host = builder.AddBehindDotHuMigrator().Build();
        await using var scope = host.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var context = services.GetRequiredService<AbstractCoreContext>();
        var modules = services.GetServices<IModuleMigrator>().ToArray();
        Assert.Equal(new[] { "contact", "fansub", "forum" }, modules.Select(module => module.Module).Order());
        Assert.Same(context, services.GetRequiredService<IFanSubContext>());
        Assert.Same(context, services.GetRequiredService<IForumContext>());
        Assert.Same(context, services.GetRequiredService<IContactContext>());
        await services.GetRequiredService<ICoreDatabaseMigrator>().MigrateAsync();
        var timestamp = new DateTimeOffset(1969, 12, 31, 23, 59, 59, TimeSpan.Zero).AddTicks(1234567);
        if (upgrade)
        {
            await context.Database.ExecuteSqlRawAsync("CREATE TABLE \"ExistingSiteData\" (\"Value\" INTEGER NOT NULL)");
            await context.Database.ExecuteSqlRawAsync("INSERT INTO \"ExistingSiteData\" (\"Value\") VALUES (42)");
            await context.Database.ExecuteSqlAsync($"""
                INSERT INTO "AuditLogEntries" ("Id", "EntityName", "EntityKey", "Action", "Timestamp")
                VALUES ({Guid.NewGuid()}, {"Existing"}, {"existing"}, {"Created"}, {timestamp.UtcTicks})
                """);
        }

        foreach (var module in modules)
        {
            await module.MigrateAsync();
            Assert.Empty(await module.PendingMigrationsAsync());
            await module.MigrateAsync();
        }

        Assert.Equal(0, await services.GetRequiredService<IFanSubContext>().IntellectualProperties.CountAsync());
        Assert.Equal(0, await services.GetRequiredService<IForumContext>().ForumBoards.CountAsync());
        Assert.Equal(0, await services.GetRequiredService<IContactContext>().ContactForms.CountAsync());
        if (upgrade)
        {
            Assert.Equal(42, await context.Database.SqlQueryRaw<int>("SELECT \"Value\" FROM \"ExistingSiteData\"").SingleAsync());
            Assert.Equal(timestamp, await context.AuditLogEntries
                .Where(entry => entry.EntityName == "Existing")
                .Select(entry => entry.Timestamp)
                .SingleAsync());
        }
    }
}
