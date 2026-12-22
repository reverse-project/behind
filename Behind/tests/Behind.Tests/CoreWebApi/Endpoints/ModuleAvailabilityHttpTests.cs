using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Behind.Common.WebApi.Middleware;
using Behind.Core.Tools;
using Behind.Core.Database;
using Behind.Core.Database.Sqlite;
using Behind.Core.Domain;
using Behind.Core.WebApi.Endpoints;
using Behind.FanSub.Common;
using Behind.Web;
using Behind.Web.Tools;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.CoreWebApi.Endpoints;

public sealed class ModuleAvailabilityHttpTests : IAsyncLifetime
{
    private readonly string directory = Directory.CreateTempSubdirectory("behind-module-switches-").FullName;
    private WebApplication application = null!;
    private HttpClient client = null!;

    public async Task InitializeAsync()
    {
        new StartupSetupRequest(Path.Combine(directory, "data"), directory, "issuer", "audience",
            false, "password", false, false) { Modules = WebToolsModules.Catalog }.Run(TextWriter.Null);
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = directory });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.AddWeb();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Backend:Scheduler:Enabled"] = "false",
            ["Backend:Modules:contact"] = "false",
            ["Backend:Modules:fansub"] = "false",
            ["Backend:Modules:quotes"] = "false",
            ["Backend:Modules:sport"] = "false",
            ["Backend:Modules:forum"] = "false",
            ["Backend:Modules:markdownviewer"] = "false",
            ["Backend:Modules:database-migrator"] = "false"
        });
        application = builder.Build().UseWeb();
        await using (var scope = application.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AbstractCoreContext>().Database.EnsureCreatedAsync();
        }
        await application.StartAsync();
        var address = application.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        client = new HttpClient { BaseAddress = new Uri(address) };
    }

    public async Task DisposeAsync()
    {
        client?.Dispose();
        if (application is not null)
        {
            await application.DisposeAsync();
        }
        Directory.Delete(directory, true);
    }

    [Fact]
    public async Task ProfileSectionsWorkWithFanSubEnabledAndDisabled()
    {
        Guid userId;
        await using (var scope = application.Services.CreateAsyncScope())
        {
            var hostContext = scope.ServiceProvider.GetRequiredService<AbstractCoreContext>();
            var options = new DbContextOptionsBuilder<CoreContextSqlite>()
                .UseSqlite(hostContext.Database.GetConnectionString())
                .Options;
            await using var context = new CoreContextSqlite(options);
            var user = new HumanUser("Profile User", [new Email("profile-sections@test.com")], None);
            await context.Users.AddAsync(user);
            userId = context.Entry(user).Property<Guid>("Id").CurrentValue;
            await context.SaveChangesAsync();
        }

        var disabled = await client.GetFromJsonAsync<PublicProfileEndpoints.ProfileSectionsResponse>(
            $"/users/profiles/{userId}/sections");
        Assert.Empty(disabled!.Sections);

        application.Configuration["Backend:Modules:fansub"] = "true";
        var enabled = await client.GetFromJsonAsync<PublicProfileEndpoints.ProfileSectionsResponse>(
            $"/users/profiles/{userId}/sections");
        Assert.Empty(enabled!.Sections);
    }

    [Fact]
    public async Task EveryModuleEndpointAndFrontendAssetIsBlockedAndCoreRemainsAvailable()
    {
        var routes = ((IEndpointRouteBuilder)application).DataSources.SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>().Where(endpoint => endpoint.Metadata.GetMetadata<ModuleEndpoint>() is not null).ToArray();
        Assert.Equal(["contact", "database-migrator", "fansub", "forum", "markdownviewer", "quotes", "sport"],
            routes.Select(route => route.Metadata.GetMetadata<ModuleEndpoint>()!.Key).Distinct().Order());

        foreach (var route in routes)
        {
            var path = Regex.Replace(route.RoutePattern.RawText!, @"\{[^}]+\}", match =>
                match.Value.Contains(":guid", StringComparison.OrdinalIgnoreCase)
                    ? "11111111-1111-1111-1111-111111111111"
                    : match.Value.Contains(":int", StringComparison.OrdinalIgnoreCase) ? "1" : "test",
                RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            foreach (var method in route.Metadata.GetMetadata<HttpMethodMetadata>()!.HttpMethods)
            {
                using var request = new HttpRequestMessage(new HttpMethod(method), path);
                using var response = await client.SendAsync(request);
                Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{method} {path}: {response.StatusCode}");
            }
        }

        using var asset = await client.GetAsync("/modules/forum/locales/en-US.json");
        Assert.Equal(HttpStatusCode.NotFound, asset.StatusCode);
        using var fanSubAsset = await client.GetAsync("/modules/fansub/locales/en-US.json");
        Assert.Equal(HttpStatusCode.NotFound, fanSubAsset.StatusCode);
        var modules = await client.GetFromJsonAsync<ModulesResponse>("/modules");
        Assert.Equal("core", Assert.Single(modules!.Modules).Key);
        Assert.DoesNotContain("Forum.Read", modules.AvailableGrants);
        Assert.DoesNotContain(FanSubModuleNames.CatalogReadGrant, modules.AvailableGrants);
        using var core = await client.GetAsync("/index.html");
        Assert.Equal(HttpStatusCode.OK, core.StatusCode);
        using var openApi = await client.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, openApi.StatusCode);

        application.Configuration["Backend:Modules:forum"] = "true";
        modules = await client.GetFromJsonAsync<ModulesResponse>("/modules");
        Assert.Equal(["core", "forum"], modules!.Modules.Select(module => module.Key).Order());
        Assert.Contains("Forum.Read", modules.AvailableGrants);
        using var restored = await client.GetAsync("/modules/forum/locales/en-US.json");
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);

        application.Configuration["Backend:Modules:fansub"] = "true";
        modules = await client.GetFromJsonAsync<ModulesResponse>("/modules");
        Assert.Equal(["core", "fansub", "forum"], modules!.Modules.Select(module => module.Key).Order());
        Assert.Contains(FanSubModuleNames.CatalogReadGrant, modules.AvailableGrants);
        using var restoredFanSubAsset = await client.GetAsync("/modules/fansub/locales/en-US.json");
        Assert.Equal(HttpStatusCode.OK, restoredFanSubAsset.StatusCode);
        using var protectedFanSubRoute = await client.GetAsync("/fansub/manage/intellectual-properties");
        Assert.Contains(protectedFanSubRoute.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
        var assignmentRoutes = new (HttpMethod Method, string Path)[]
        {
            (HttpMethod.Get, "/fansub/manage/intellectual-properties/11111111-1111-1111-1111-111111111111/genres"),
            (HttpMethod.Get, "/fansub/manage/works/11111111-1111-1111-1111-111111111111/genres"),
            (HttpMethod.Get, "/fansub/manage/works/11111111-1111-1111-1111-111111111111/genres/effective"),
            (HttpMethod.Post, "/fansub/manage/intellectual-properties/11111111-1111-1111-1111-111111111111/genres/22222222-2222-2222-2222-222222222222"),
            (HttpMethod.Post, "/fansub/manage/works/11111111-1111-1111-1111-111111111111/genres/22222222-2222-2222-2222-222222222222")
        };
        foreach (var (method, path) in assignmentRoutes)
        {
            using var request = new HttpRequestMessage(method, path);
            using var response = await client.SendAsync(request);
            Assert.Contains(response.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
        }
        using var protectedCredits = await client.GetAsync(
            "/fansub/manage/releases/11111111-1111-1111-1111-111111111111/credits?releaseVersion=1");
        Assert.Contains(protectedCredits.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
        using var protectedModerationCredits = await client.GetAsync(
            "/fansub/moderation/releases/11111111-1111-1111-1111-111111111111/credits?releaseVersion=1");
        Assert.Contains(protectedModerationCredits.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
        using var anonymousFavourite = await client.PutAsync(
            "/fansub/favourites/ip/11111111-1111-1111-1111-111111111111", null);
        Assert.Contains(anonymousFavourite.StatusCode, new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden });
    }
}
