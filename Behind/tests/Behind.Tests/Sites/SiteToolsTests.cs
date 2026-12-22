using System.Text.Json;
using Behind.Common.Modules;
using Behind.Common.WebApi.Middleware;
using Behind.Core.Tools;
using Behind.Core.WebApi.Settings;
using Behind.FanSub.Common;
using Behind.Sites.FSE;
using Behind.Sites.FSE.Tools;
using Behind.Sites.RPDotHu;
using Behind.Sites.RPDotHu.Tools;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.Tests.Sites;

public sealed class SiteToolsTests
{
    [Theory]
    [InlineData("fse", "Sport")]
    [InlineData("rpdothu", "Contact")]
    public void ToolCatalogsIncludeDatabaseMigratorAndSiteModule(string site, string siteModule)
    {
        var catalog = site == "fse" ? FseToolsModules.Catalog : RpDotHuToolsModules.Catalog;

        Assert.Contains(catalog.Modules, module => module.Key == "core");
        Assert.Contains(catalog.Modules, module => module.Key == "database-migrator");
        Assert.Contains(catalog.Modules, module => module.Key == siteModule.ToLowerInvariant());
    }

    [Theory]
    [InlineData("fse")]
    [InlineData("rpdothu")]
    public async Task ToolsGenerateConfigurationForInstalledSiteModules(string site)
    {
        using var configuration = new TemporarySiteConfiguration(site);
        var catalog = site == "fse" ? FseToolsModules.Catalog : RpDotHuToolsModules.Catalog;
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = configuration.ConfigDirectory
        });
        if (site == "fse")
        {
            builder.AddFse();
        }
        else
        {
            builder.AddRpDotHu();
        }

        await using var app = builder.Build();
        if (site == "fse")
        {
            app.UseFse();
        }
        else
        {
            app.UseRpDotHu();
        }
        var installed = app.Services.GetRequiredService<ModuleCatalog>();
        Assert.Equal(installed.Modules.Select(module => module.Key).Order(), catalog.Modules.Select(module => module.Key).Order());
        Assert.DoesNotContain(installed.Modules, module => module.Key == FanSubModuleNames.Key);
        Assert.DoesNotContain(
            ((IEndpointRouteBuilder)app).DataSources.SelectMany(source => source.Endpoints),
            endpoint => endpoint.Metadata.GetMetadata<ModuleEndpoint>()?.Key == FanSubModuleNames.Key);

        var configDirectory = Path.Combine(configuration.Root, "generated-config");
        var request = new StartupSetupRequest(
            Path.Combine(configuration.Root, "generated-data"),
            configDirectory,
            StartupSetupRequest.DefaultIssuer,
            StartupSetupRequest.DefaultAudience,
            false,
            "temporary-site-tools",
            false,
            false) { Modules = catalog };
        request.Run(TextWriter.Null);

        using var backend = JsonDocument.Parse(File.ReadAllText(Path.Combine(configDirectory, "backend.json")));
        var switches = backend.RootElement.GetProperty("Backend").GetProperty("Modules");
        Assert.False(switches.TryGetProperty(FanSubModuleNames.Key, out _));
        Assert.False(File.Exists(Path.Combine(configDirectory, "fansub.json")));
        Assert.Equal(
            installed.Modules.Where(module => module.Key != ModuleAvailability.RequiredModule).Select(module => module.Key).Order(),
            switches.EnumerateObject().Select(property => property.Name).Order());
        Assert.All(switches.EnumerateObject(), property => Assert.True(property.Value.GetBoolean()));
        Assert.Equal(
            ConfigurationFileCatalog.DefaultNames.Concat(installed.Modules.SelectMany(module => module.ConfigurationFiles)).Distinct().Order(),
            Directory.GetFiles(configDirectory).Select(Path.GetFileName).Order());
    }
}
