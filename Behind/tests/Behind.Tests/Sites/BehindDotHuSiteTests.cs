using System.Text.Json;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Contact.Database;
using Behind.Contact.Domain;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Domain;
using Behind.Core.WebApi.Layouts;
using Behind.FanSub.Database;
using Behind.FanSub.Domain;
using Behind.Forum.Database;
using Behind.Forum.Domain;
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
using Microsoft.Extensions.Options;

namespace Behind.Tests.Sites;

public sealed class BehindDotHuSiteTests
{
    private static DirectoryInfo SolutionDirectory()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Directory.Packages.props")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return directory;
    }

    private static string Read(string name)
    {
        var path = Path.Combine(SolutionDirectory().FullName, "src", "Sites", "Behind.Sites.BehindDotHu", name);
        Assert.True(File.Exists(path), name);
        return File.ReadAllText(path);
    }

    private static JsonElement ReadJson(string name)
    {
        var path = Path.IsPathRooted(name)
            ? name
            : name.StartsWith("../", StringComparison.Ordinal)
                ? Path.Combine(SolutionDirectory().FullName, "src", name[3..])
                : Path.Combine(SolutionDirectory().FullName, name);
        using var document = JsonDocument.Parse(File.ReadAllText(path));
        return document.RootElement.Clone();
    }

    [Fact]
    public void IndexSkipLinkIsLocalizedAndWorksOutsideChromeBindings()
    {
        var index = Read("wwwroot/index.html");
        var skip = index.IndexOf("class=\"bh-skip-link\"");
        var header = index.IndexOf("<header id=\"header-container\"");
        var footer = index.IndexOf("<footer id=\"footer-container\"");

        Assert.True(skip >= 0);
        Assert.True(skip < header);
        Assert.True(skip < footer);
        Assert.Contains("<button type=\"button\" class=\"bh-skip-link\"", index);
        Assert.DoesNotContain("href=\"#main-container\"", index);
        Assert.Contains("data-bind=\"t: 'app.skipToContent'\"", index);
        Assert.Contains("class=\"bh-skip-link\" data-bind=\"t: 'app.skipToContent'\"></button>", index);
        Assert.DoesNotContain("Ugrás a tartalomra</button>", index);
        Assert.Contains("<main id=\"main-container\"", index);
        Assert.Contains("tabindex=\"-1\"", index);
    }

    [Fact]
    public void SkipToContentHasEnglishAndHungarianLocaleMessages()
    {
        var english = ReadJson("../Core/Behind.Core.WebApi/Frontend/locales/en-US.json");
        var hungarian = ReadJson("../Core/Behind.Core.WebApi/Frontend/locales/hu-HU.json");

        Assert.Equal("Skip to content", english.GetProperty("messages").GetProperty("app.skipToContent").GetString());
        Assert.Equal("Ugrás a tartalomra", hungarian.GetProperty("messages").GetProperty("app.skipToContent").GetString());
    }

    [Fact]
    public void SkinBindsAndFocusesTheStandaloneSkipLink()
    {
        var skin = Read("wwwroot/js/skin.js");

        Assert.Contains("window.require([\"config\"]", skin);
        Assert.Contains("window.require([\"ko\", \"models/i18n\"]", skin);
        Assert.Contains("ko.applyBindings(i18n, link)", skin);
        Assert.DoesNotContain("i18n.locale.subscribe", skin);
        Assert.DoesNotContain("i18n.apply()", skin);
        Assert.Contains("main.focus()", skin);
        Assert.Contains("main.scrollIntoView()", skin);
    }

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

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task LayoutReadRejectsMissingDataDirectoryAndRecovers(string? directory)
    {
        using var configuration = new TemporarySiteConfiguration("behinddothu");
        var current = new BackendConfiguration { DataDirectory = directory };
        var options = Substitute.For<IOptions<BackendConfiguration>>();
        options.Value.Returns(_ => current);
        using var layouts = new BehindDotHuLayoutService(options, BehindDotHuToolsModules.Catalog);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => layouts.Read(CancellationToken.None));
        Assert.Equal("Backend:DataDirectory must be configured.", error.Message);

        current = current with { DataDirectory = configuration.DataDirectory };
        var recovered = await layouts.Read(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Contains(recovered.Assignments, assignment => assignment.Route == "#/" && assignment.Layout == "behind-home");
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

    [Fact]
    public async Task ReadAndSaveUseOneLayoutSnapshot()
    {
        using var configuration = new TemporarySiteConfiguration("behinddothu");
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = configuration.ConfigDirectory });
        await using var app = builder.AddBehindDotHu().Build();
        var layouts = Assert.IsType<BehindDotHuLayoutService>(app.Services.GetRequiredService<ILayoutService>());
        var before = await layouts.Read(CancellationToken.None);
        var edited = before with
        {
            Layouts = before.Layouts.Select(layout => layout.Id == "behind-home"
                ? layout with { Name = "Snapshot home" }
                : layout).ToArray()
        };

        var reachedBoundary = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var saveAcquired = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        layouts.ReadSnapshotBoundary = () =>
        {
            reachedBoundary.TrySetResult();
            return releaseRead.Task;
        };
        layouts.SaveAcquired = () => saveAcquired.TrySetResult();
        Assert.False(File.Exists(Path.Combine(configuration.DataDirectory, "layouts.json")));
        var read = layouts.Read(CancellationToken.None);
        Task<LayoutSaveResult> save;
        try
        {
            await reachedBoundary.Task.WaitAsync(TimeSpan.FromSeconds(10));
            save = layouts.Save(edited, false, CancellationToken.None);
            Assert.False(saveAcquired.Task.IsCompleted);
            Assert.False(save.IsCompleted);
            Assert.False(File.Exists(Path.Combine(configuration.DataDirectory, "layouts.json")));
        }
        finally
        {
            releaseRead.TrySetResult();
        }

        var snapshot = await read;
        Assert.Equal(0, snapshot.Revision);
        Assert.Equal("Behind home", Assert.Single(snapshot.Layouts, layout => layout.Id == "behind-home").Name);
        Assert.Contains(snapshot.Assignments, assignment => assignment.Route == "#/" && assignment.Layout == "behind-home");
        Assert.True((await save).Error.Match(() => true, _ => false));
        Assert.True(saveAcquired.Task.IsCompleted);
        var persisted = await layouts.Read(CancellationToken.None);
        Assert.Equal(1, persisted.Revision);
        Assert.Equal("Snapshot home", Assert.Single(persisted.Layouts, layout => layout.Id == "behind-home").Name);
        Assert.Contains(persisted.Assignments, assignment => assignment.Route == "#/" && assignment.Layout == "behind-home");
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
    [InlineData(false, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, false, false)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, true, true)]
    public void SiteModelContainsOnlyInstalledModuleEntities(bool postgres, bool contact, bool forum, bool fansub)
    {
        var catalog = new ModuleCatalog(BehindDotHuToolsModules.Catalog.Modules.Where(module => module.Key switch
        {
            "contact" => contact,
            "forum" => forum,
            "fansub" => fansub,
            _ => true
        }).ToArray());
        using AbstractCoreContext context = postgres
            ? new BehindDotHuContextPostgres(
                new DbContextOptionsBuilder<BehindDotHuContextPostgres>().UseNpgsql("Host=localhost;Database=behind").Options,
                catalog)
            : new BehindDotHuContextSqlite(
                new DbContextOptionsBuilder<BehindDotHuContextSqlite>().UseSqlite("Data Source=:memory:").Options,
                catalog);

        Assert.NotNull(context.Model.FindEntityType(typeof(User)));
        Assert.Equal(contact, context.Model.FindEntityType(typeof(ContactForm)) is not null);
        Assert.Equal(contact, context.Model.FindEntityType(typeof(ContactRequest)) is not null);
        Assert.Equal(forum, context.Model.FindEntityType(typeof(ForumBoard)) is not null);
        Assert.Equal(forum, context.Model.FindEntityType(typeof(ForumPost)) is not null);
        Assert.Equal(fansub, context.Model.FindEntityType(typeof(Work)) is not null);
        Assert.Equal(fansub, context.Model.FindEntityType(typeof(Release)) is not null);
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
        await using var postgres = PostgresTestContainer.Builder(image).WithLabel("behind.test", "behinddothu").Build();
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
