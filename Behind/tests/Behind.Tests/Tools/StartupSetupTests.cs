using System.CommandLine;
using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common.Configuration;
using Behind.Common.Database.Modules;
using Behind.Common.Converters;
using Behind.Common.Logging;
using Behind.Common.Modules;
using Behind.Common.WebApi.Infrastructure.StaticFiles;
using Behind.Common.Security;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Tools;
using Behind.Core.WebApi;
using Behind.Core.WebApi.Settings;
using Behind.FanSub.Common;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Postgres;
using Behind.FanSub.Database.Sqlite;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi;
using Behind.Forum.Common;
using Behind.MarkdownViewer.Common;
using Behind.Web;
using Behind.Web.Database.Migrator;
using Behind.Web.Tools;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Tools;

public sealed class StartupSetupTests : IDisposable
{
    private const string Password = "pw-123";

    private readonly string _root = Path.Combine(Environment.CurrentDirectory, ".test-data", $"behind-startup-{Guid.NewGuid():N}");

    private string DataDirectory => Path.Combine(_root, "data");

    private string ConfigDirectory => Path.Combine(_root, "config");

    private string SecurityPath => Path.Combine(ConfigDirectory, "security.json");

    private string DatabasePath => Path.Combine(ConfigDirectory, "database.json");

    private string BackendPath => Path.Combine(ConfigDirectory, "backend.json");
    private string CachingPath => Path.Combine(ConfigDirectory, "caching.json");

    private string FrontendPath => Path.Combine(ConfigDirectory, "frontend.json");

    private string EmailPath => Path.Combine(ConfigDirectory, "email.json");

    private string AppSettingsPath => Path.Combine(ConfigDirectory, "appsettings.json");

    private string ForumPath => Path.Combine(ConfigDirectory, "forum.json");

    private string MarkdownViewerPath => Path.Combine(ConfigDirectory, "markdownviewer.json");
    private string DatabaseMigratorPath => Path.Combine(ConfigDirectory, "databasemigrator.json");

    private string CertificatePath => Path.Combine(DataDirectory, "dataprotection.pfx");

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, true);
        }
    }

    private StartupSetupRequest Request(bool force = false, bool skipExisting = false, bool emailConfirmation = false) =>
        new(
            DataDirectory,
            ConfigDirectory,
            StartupSetupRequest.DefaultIssuer,
            StartupSetupRequest.DefaultAudience,
            emailConfirmation,
            Password,
            force,
            skipExisting) { Modules = WebToolsModules.Catalog };

    private static JsonElement Section(string path, string name) =>
        JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty(name);

    private static IConfigurationRoot Load(string path) =>
        new ConfigurationBuilder().AddJsonFile(path).Build();

    private static T Bind<T>(string path, string section) =>
        Load(path).GetSection(section).Get<T>()!;

    private static string Json<T>(T value) => JsonSerializer.Serialize(value);

    [Fact]
    public void Run_CreatesAllConfigurationFilesAndCertificate()
    {
        Request().Run(new StringWriter());

        Assert.True(File.Exists(SecurityPath));
        Assert.True(File.Exists(DatabasePath));
        Assert.True(File.Exists(BackendPath));
        Assert.True(File.Exists(CachingPath));
        Assert.True(File.Exists(FrontendPath));
        Assert.True(File.Exists(EmailPath));
        Assert.True(File.Exists(AppSettingsPath));
        Assert.True(File.Exists(ForumPath));
        Assert.True(File.Exists(MarkdownViewerPath));
        Assert.True(File.Exists(DatabaseMigratorPath));
        Assert.False(File.Exists(Path.Combine(ConfigDirectory, ".helm-database.json")));
        Assert.False(File.Exists(Path.Combine(ConfigDirectory, ".helm-caching.json")));
        using var certificate = CertificatePath.LoadCertificate(Password);
        Assert.True(certificate.HasPrivateKey);
        Assert.True(Directory.Exists(Path.Combine(DataDirectory, "DataProtection-Keys")));
    }

    [Fact]
    public void Run_SecurityFileIsLoadableAsSecurityConfigurationWithAllSecrets()
    {
        Request(emailConfirmation: true).Run(new StringWriter());

        OptionTypeConverterRegistration.Register<SecretKey>();
        OptionTypeConverterRegistration.Register<JwtSettings>();
        OptionTypeConverterRegistration.Register<MagicLinkSettings>();
        OptionTypeConverterRegistration.Register<DataProtectionSettings>();
        OptionTypeConverterRegistration.Register<ElevationSettings>();
        var security = new ConfigurationBuilder()
            .AddJsonFile(SecurityPath)
            .Build()
            .GetSection(SecurityConfiguration.SectionName)
            .GetOptionAware<SecurityConfiguration>()
            .Match(
                () => throw new InvalidOperationException("Generated security configuration should bind."),
                value => value);

        Assert.True(security.EmailConfirmation);
        Assert.True(security.IsElevationEnabled);
        Assert.IsType<Totp>(security.SecretKey.Match(() => null!, key => key));
        Assert.IsType<Totp>(security.DeveloperElevationSecretKey.Match(() => null!, key => key));
        Assert.Equal(
            JwtSettings.GeneratedSigningKeyLength,
            security.Jwt.Match(() => null!, jwt => jwt).SigningKey.Length);
        Assert.Equal(StartupSetupRequest.DefaultIssuer, security.Jwt.Match(() => null!, jwt => jwt).Issuer);
        Assert.Equal(StartupSetupRequest.DefaultAudience, security.Jwt.Match(() => null!, jwt => jwt).Audience);
        Assert.NotEqual(Guid.Empty, security.MagicLink.Match(() => null!, link => link).ActualSecret.Value);
        var dataProtection = security.DataProtection.Match(() => null!, settings => settings);
        Assert.Equal(Path.GetFullPath(CertificatePath), dataProtection.CertificatePath);
        Assert.Equal(Path.GetFullPath(Path.Combine(DataDirectory, "DataProtection-Keys")), dataProtection.KeysPath);
        Assert.Equal(Password, dataProtection.CertificatePassword);
    }

    [Fact]
    public void Run_SecretsAreDifferentOnEveryRun()
    {
        Request().Run(new StringWriter());
        string first = File.ReadAllText(SecurityPath);

        Request(force: true).Run(new StringWriter());

        Assert.NotEqual(first, File.ReadAllText(SecurityPath));
    }

    [Fact]
    public void Run_DatabaseFileUsesSqliteInTheDataDirectory()
    {
        Request().Run(new StringWriter());

        var database = Section(DatabasePath, "Database");
        Assert.Equal("Sqlite", database.GetProperty("Provider").GetString());
        Assert.Equal("DefaultConnection", database.GetProperty("Key").GetString());
        Assert.Equal(
            $"Data Source={Path.GetFullPath(Path.Combine(DataDirectory, "web.db"))}",
            Section(DatabasePath, "ConnectionStrings").GetProperty("DefaultConnection").GetString());
    }

    [Fact]
    public void Run_BackendFilePointsToTheDataDirectory()
    {
        Request().Run(new StringWriter());

        Assert.Equal(
            Path.GetFullPath(DataDirectory),
            Section(BackendPath, "Backend").GetProperty("DataDirectory").GetString());
    }

    [Fact]
    public void Run_FrontendFileHasEditableSiteAndSitesSettings()
    {
        Request().Run(new StringWriter());

        var frontend = Section(FrontendPath, "Frontend");
        Assert.Equal("Behind", frontend.GetProperty("Site").GetProperty("Title").GetString());
        Assert.Equal("en-US", frontend.GetProperty("Site").GetProperty("DefaultLocale").GetString());
        Assert.Equal(
            SitesConfiguration.DefaultMaxImageBytes,
            frontend.GetProperty("Sites").GetProperty("MaxImageBytes").GetInt64());
    }

    [Fact]
    public void Run_FrontendFileHasEditableCarouselSettings()
    {
        Request().Run(new StringWriter());

        var carousels = Section(FrontendPath, "Frontend").GetProperty("Carousels");
        Assert.Equal(CarouselsConfiguration.DefaultMaxSlides, carousels.GetProperty("MaxSlides").GetInt32());
        Assert.Equal(CarouselsConfiguration.DefaultMinIntervalSeconds, carousels.GetProperty("MinIntervalSeconds").GetInt32());
        Assert.Equal(CarouselsConfiguration.DefaultMaxIntervalSeconds, carousels.GetProperty("MaxIntervalSeconds").GetInt32());
        Assert.Equal(CarouselsConfiguration.DefaultIntervalSeconds, carousels.GetProperty("IntervalSeconds").GetInt32());
        Assert.Equal(CarouselsConfiguration.DefaultMaxCaptionLength, carousels.GetProperty("MaxCaptionLength").GetInt32());
        Assert.Equal(CarouselsConfiguration.DefaultMaxImageBytes, carousels.GetProperty("MaxImageBytes").GetInt64());
        Assert.Equal(ImageThumbnailExtensions.MaxPixels, Section(FrontendPath, "Frontend").GetProperty("Galleries").GetProperty("MaxDecodedPixels").GetInt64());
    }

    [Fact]
    public void Run_GeneratesEveryConfigurationFileOfTheWebHostAndItsModules()
    {
        Request().Run(new StringWriter());

        string[] expected =
        [
            ..ConfigurationFileCatalog.DefaultNames
                .Concat(new[]
                    {
                        CoreModule.Descriptor,
                        Behind.Contact.WebApi.ContactModule.Descriptor,
                        Behind.FanSub.WebApi.FanSubModule.Descriptor,
                        Behind.Forum.WebApi.ForumModule.Descriptor,
                        Behind.DatabaseMigrator.WebApi.DatabaseMigratorModule.Descriptor,
                        Behind.MarkdownViewer.WebApi.MarkdownViewerModule.Descriptor,
                        Behind.Quotes.WebApi.QuotesModule.Descriptor,
                        Behind.Sport.WebApi.SportModule.Descriptor
                    }
                    .SelectMany(module => module.ConfigurationFiles))
                .Distinct()
                .Order()
        ];

        Assert.Equal(expected, Directory.GetFiles(ConfigDirectory).Select(Path.GetFileName).Order());
    }

    [Fact]
    public void Run_GeneratesDatabaseMigratorConfigurationFromItsModuleDescriptor()
    {
        Request().Run(TextWriter.Null);

        var configuration = Load(DatabaseMigratorPath);
        Assert.Equal("SourceConnection", configuration["DatabaseMigrator:SourceKey"]);
        Assert.Equal("TargetConnection", configuration["DatabaseMigrator:TargetKey"]);
        Assert.Equal("Sqlite", configuration["DatabaseMigrator:SourceProvider"]);
        Assert.Equal("Sqlite", configuration["DatabaseMigrator:TargetProvider"]);
        Assert.Equal("False", configuration["DatabaseMigrator:IncrementalEnabled"]);
    }

    [Fact]
    public void BundledCatalog_MatchesModulesRegisteredByTheWebHost()
    {
        Request().Run(TextWriter.Null);
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = ConfigDirectory });
        builder.AddWeb();
        var installed = builder.Services
            .Where(service => service.ServiceType == typeof(ModuleDescriptor))
            .Select(service => Assert.IsType<ModuleDescriptor>(service.ImplementationInstance))
            .Select(module => module.Key)
            .Order();

        Assert.Equal(installed, WebToolsModules.Catalog.Modules.Select(module => module.Key).Order());
    }

    [Fact]
    public async Task WebHost_RegistersMigratorsForItsDatabaseModules()
    {
        Request().Run(TextWriter.Null);
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = ConfigDirectory });
        builder.AddWeb();
        await using var application = builder.Build();
        await using var scope = application.Services.CreateAsyncScope();

        Assert.Equal(
            ["contact", "fansub", "forum", "quotes", "sport"],
            scope.ServiceProvider.GetServices<IModuleMigrator>().Select(migrator => migrator.Module).Order());
    }

    [Fact]
    public async Task WebMigrator_AppliesFanSubMigrationsToTheHostDatabase()
    {
        Request().Run(TextWriter.Null);
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = ConfigDirectory });
        builder.AddWebMigrator();
        using var host = builder.Build();
        await using var scope = host.Services.CreateAsyncScope();
        var core = scope.ServiceProvider.GetRequiredService<ICoreDatabaseMigrator>();
        var module = Assert.Single(
            scope.ServiceProvider.GetServices<IModuleMigrator>(),
            migrator => migrator.Module == FanSubModuleNames.Key);
        var context = scope.ServiceProvider.GetRequiredService<AbstractCoreContext>();
        var moduleContext = scope.ServiceProvider.GetRequiredService<FanSubContextSqlite>();

        Assert.Same(context, scope.ServiceProvider.GetRequiredService<IFanSubContext>());
        Assert.Equal(context.Database.GetConnectionString(), moduleContext.Database.GetConnectionString());
        Assert.Contains(FanSubModule.Descriptor.MigrationsHistoryTable,
            moduleContext.GetService<IHistoryRepository>().GetCreateScript());

        await core.MigrateAsync();
        await module.MigrateAsync();
        await module.MigrateAsync();

        Assert.Empty(await module.PendingMigrationsAsync());
        Assert.Equal(0, await context.Set<Work>().CountAsync());
    }

    [Fact]
    public async Task WebMigrator_RegistersThePostgresFanSubMigrationProvider()
    {
        Request().Run(TextWriter.Null);
        var database = JsonNode.Parse(File.ReadAllText(DatabasePath))!;
        database["Database"]!["Provider"] = "Postgres";
        database["ConnectionStrings"]!["DefaultConnection"] = "Host=localhost;Database=behind;Username=test;Password=test";
        File.WriteAllText(DatabasePath, database.ToJsonString());

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = ConfigDirectory });
        builder.AddWebMigrator();
        using var host = builder.Build();
        await using var scope = host.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AbstractCoreContext>();
        var moduleContext = scope.ServiceProvider.GetRequiredService<FanSubContextPostgres>();
        var module = Assert.Single(
            scope.ServiceProvider.GetServices<IModuleMigrator>(),
            migrator => migrator.Module == FanSubModuleNames.Key);

        Assert.Same(context, scope.ServiceProvider.GetRequiredService<IFanSubContext>());
        Assert.Equal(context.Database.GetConnectionString(), moduleContext.Database.GetConnectionString());
        Assert.Contains(FanSubModule.Descriptor.MigrationsHistoryTable,
            moduleContext.GetService<IHistoryRepository>().GetCreateScript());
        Assert.NotEmpty(module.MigrationsAsync(context.Database.GetConnectionString()!));
    }

    [Fact]
    public void Run_BackendFileBindsToTheDefaultsOfEveryBackendSection()
    {
        Request().Run(new StringWriter());

        var modules = Bind<BackendConfiguration>(BackendPath, BackendConfiguration.SectionName).Modules;
        var optionalModules = new[]
        {
            Behind.Contact.WebApi.ContactModule.Descriptor,
            Behind.DatabaseMigrator.WebApi.DatabaseMigratorModule.Descriptor,
            Behind.FanSub.WebApi.FanSubModule.Descriptor,
            Behind.Forum.WebApi.ForumModule.Descriptor,
            Behind.MarkdownViewer.WebApi.MarkdownViewerModule.Descriptor,
            Behind.Quotes.WebApi.QuotesModule.Descriptor,
            Behind.Sport.WebApi.SportModule.Descriptor
        };
        Assert.Equal(optionalModules.Select(module => module.Key).Order(), modules.Keys.Order());
        Assert.All(modules.Values, Assert.True);
        Assert.Equal(new ContentRestrictionsConfiguration(), Bind<ContentRestrictionsConfiguration>(BackendPath, ContentRestrictionsConfiguration.SectionName));
        Assert.Equal(new DownloadsConfiguration(), Bind<DownloadsConfiguration>(BackendPath, DownloadsConfiguration.SectionName));
        Assert.Equal(new CommentsConfiguration(), Bind<CommentsConfiguration>(BackendPath, CommentsConfiguration.SectionName));
        Assert.Equal(new AccountsConfiguration(), Bind<AccountsConfiguration>(BackendPath, AccountsConfiguration.SectionName));
        var mcp = Bind<McpConfiguration>(BackendPath, McpConfiguration.SectionName);
        Assert.False(mcp.Enabled);
        Assert.Equal(new McpConfiguration().MaxRequestBytes, mcp.MaxRequestBytes);
        Assert.Equal(new McpConfiguration().MaxResponseBytes, mcp.MaxResponseBytes);
        Assert.Empty(mcp.AllowedOrigins);
        Assert.Equal(new SchedulerConfiguration(), Bind<SchedulerConfiguration>(BackendPath, SchedulerConfiguration.SectionName));
        var forwarded = Bind<ForwardedHeadersConfiguration>(BackendPath, ForwardedHeadersConfiguration.SectionName);
        Assert.False(forwarded.Enabled);
        Assert.Empty(forwarded.KnownForwarders);
        Assert.Equal(new ForwardedHeadersConfiguration().ForwardLimit, forwarded.ForwardLimit);
        var backend = Section(BackendPath, "Backend");
        Assert.Empty(backend.GetProperty("ForwardedHeaders").GetProperty("KnownForwarders").EnumerateArray());
        foreach (var name in new[] { "ContentRestrictions", "Downloads", "Comments", "Accounts", "Scheduler" })
        {
            Assert.NotEmpty(backend.GetProperty(name).EnumerateObject());
        }
    }

    [Fact]
    public void Run_FrontendFileBindsToTheDefaultsOfEveryFrontendSection()
    {
        Request().Run(new StringWriter());

        Assert.Equal(new SitesConfiguration { IndexSlug = string.Empty }, Bind<SitesConfiguration>(FrontendPath, SitesConfiguration.SectionName));
        Assert.Equal(new GalleriesConfiguration(), Bind<GalleriesConfiguration>(FrontendPath, GalleriesConfiguration.SectionName));
        Assert.Equal(new CarouselsConfiguration(), Bind<CarouselsConfiguration>(FrontendPath, CarouselsConfiguration.SectionName));
        Assert.Equal(Json(FrontendOptions.Default), Json(FrontendOptions.Read(Load(FrontendPath))));
        var staticFiles = JsonNode.Parse(FrontendOptions.Default.ToConfigurationJson())!.AsObject();
        Assert.True(JsonNode.DeepEquals(staticFiles, JsonNode.Parse(File.ReadAllText(FrontendPath))!["Frontend"]!["StaticFiles"]));
        Assert.Equal(StartupSetupRequest.DefaultFrontendUrl, Load(FrontendPath)["Frontend:Url"]);
    }

    [Fact]
    public void Run_SecurityFileHasEveryMagicLinkAndOidcDefault()
    {
        Request().Run(new StringWriter());

        OptionTypeConverterRegistration.Register<SecretKey>();
        OptionTypeConverterRegistration.Register<JwtSettings>();
        OptionTypeConverterRegistration.Register<MagicLinkSettings>();
        OptionTypeConverterRegistration.Register<DataProtectionSettings>();
        OptionTypeConverterRegistration.Register<ElevationSettings>();
        var security = Load(SecurityPath)
            .GetSection(SecurityConfiguration.SectionName)
            .GetOptionAware<SecurityConfiguration>()
            .Match(
                () => throw new InvalidOperationException("Generated security configuration should bind."),
                value => value);
        var magicLink = security.MagicLink.Match(() => null!, link => link);

        Assert.False(security.ReadOnlyConfiguration);
        Assert.False(security.TwoFactorRequired);
        Assert.Equal(SecurityConfiguration.DefaultSignInNotificationTimeoutMilliseconds, security.SignInNotificationTimeoutMilliseconds);
        Assert.Equal(SecurityConfiguration.DefaultSignInNotificationTimeoutMilliseconds,
            Load(SecurityPath).GetValue<int>("Security:SignInNotificationTimeoutMilliseconds"));
        Assert.True(security.Accounts.Subaccounts);
        Assert.False(security.Accounts.LinkUnlink);
        Assert.Equal(SecurityAccountSettings.DefaultSwitchPinMaxLength, security.Accounts.SwitchPinMaxLength);
        Assert.Equal(SecurityAccountSettings.DefaultSwitchPinMaxLength, Load(SecurityPath).GetValue<int>("Security:Accounts:SwitchPinMaxLength"));
        Assert.Equal("True", Load(SecurityPath)["Security:Accounts:Subaccounts"], ignoreCase: true);
        Assert.Equal("False", Load(SecurityPath)["Security:Accounts:LinkUnlink"], ignoreCase: true);
        Assert.Equal(Some(MagicLinkSettings.DefaultRotationInterval), magicLink.RotationInterval);
        Assert.Equal(Some(MagicLinkSettings.DefaultRotationOverlap), magicLink.RotationOverlap);
        Assert.Equal(Some(MagicLinkSettings.DefaultLinkLifetime), magicLink.LinkLifetime);
        Assert.Equal(Some(MagicLinkSettings.DefaultRequestCooldown), magicLink.RequestCooldown);
        Assert.Equal(Some(MagicLinkSettings.DefaultRequestLimit), magicLink.RequestLimit);
        Assert.Equal(Some(MagicLinkSettings.DefaultRequestWindow), magicLink.RequestWindow);
        Assert.Equal(Some(MagicLinkSettings.DefaultRedeemLimit), magicLink.RedeemLimit);
        Assert.Equal(Some(MagicLinkSettings.DefaultRedeemWindow), magicLink.RedeemWindow);
        Assert.Equal(None, magicLink.OldSecret);
        Assert.Equal(Json(new OidcConfiguration()), Json(Bind<OidcConfiguration>(SecurityPath, OidcConfiguration.SectionName)));
    }

    [Fact]
    public void Run_CachingFileHasOnlyProviderAndKeyAndAnEmptyNamedConnection()
    {
        Request().Run(new StringWriter());
        OptionTypeConverterRegistration.Register<CachingKey>();
        var configuration = Load(CachingPath);
        var caching = configuration.GetSection(CachingConfiguration.SectionName)
            .GetOptionAware<CachingConfiguration>()
            .Match(
                () => throw new InvalidOperationException("Generated caching configuration should bind."),
                value => value);
        Assert.IsType<Memory>(caching.Provider);
        Assert.Equal("CachingConnection", caching.Key.Match(() => string.Empty, key => key.Value));
        Assert.Equal(string.Empty, configuration.GetConnectionString("CachingConnection"));
        Assert.Equal(new[] { "Key", "Provider" }, Section(CachingPath, "Caching")
            .EnumerateObject().Select(property => property.Name).Order());
        Assert.Null(Load(BackendPath)["Backend:Caching:Provider"]);
    }

    [Fact]
    public void Run_EmailFileUsesTheLoggerProvider()
    {
        Request().Run(new StringWriter());

        Assert.Equal(LoggerEmailConfiguration.ProviderName, Load(EmailPath)["Email:Provider"]);
    }

    [Fact]
    public void Run_AppSettingsFileHasTheLoggingDefaultsAndADisabledOpenTelemetry()
    {
        Request().Run(new StringWriter());

        using var defaults = typeof(SerilogExtensions).Assembly.GetManifestResourceStream(SerilogExtensions.DefaultsResourceName)!;
        var appSettings = JsonNode.Parse(File.ReadAllText(AppSettingsPath))!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(defaults)!["Serilog"], appSettings["Serilog"]));
        Assert.Equal("*", appSettings["AllowedHosts"]!.GetValue<string>());
        var openTelemetry = Load(AppSettingsPath)
            .GetSection(OpenTelemetryConfiguration.SectionName)
            .Get<OpenTelemetryConfiguration>(options => options.ErrorOnUnknownConfiguration = true)!;
        Assert.False(openTelemetry.IsEnabled);
        Assert.Equal(StartupSetupRequest.DefaultServiceName, openTelemetry.ServiceName);
        Assert.False(openTelemetry.Traces!.IsEnabled);
        Assert.False(openTelemetry.Metrics!.IsEnabled);
        Assert.False(openTelemetry.Logging!.IsEnabled);
    }

    [Fact]
    public void Run_ModuleFilesBindToTheModuleDefaults()
    {
        Request().Run(new StringWriter());

        Assert.Equal(new ForumSettings(), Bind<ForumSettings>(ForumPath, ForumSettings.SectionName));
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse(new ForumSettings().ToConfigurationJson()),
            JsonNode.Parse(File.ReadAllText(ForumPath))!["Forum"]));
        var markdownViewer = Load(MarkdownViewerPath).GetSection(MarkdownViewerConfiguration.SectionName)
            .GetOptionAware<MarkdownViewerConfiguration>()
            .GetOrElse(new MarkdownViewerConfiguration());
        Assert.Equal(Some(MarkdownViewerConfiguration.DefaultTitle), markdownViewer.Title);
        Assert.Equal(Some(MarkdownViewerConfiguration.DefaultDocumentName), markdownViewer.DefaultDocument);
        Assert.Equal(Some(Path.GetFullPath(Path.Combine(DataDirectory, "docs"))), markdownViewer.SourceDirectory);
        Assert.Equal(Some(Path.GetFullPath(Path.Combine(DataDirectory, "docs-site"))), markdownViewer.OutputDirectory);
    }

    [Fact]
    public void Run_UsesProvidedModuleDescriptorsForFilesFieldsAndSwitches()
    {
        var module = new ModuleDescriptor("example", "Example")
        {
            ConfigurationFiles = ["example.json"],
            ConfigurationFields =
            [
                new("example.json", "Example:Nested:Count", JsonSerializer.SerializeToElement(7),
                    value => value.ValueKind == JsonValueKind.Number),
                new("example.json", "Example:Nested:Directory", JsonSerializer.SerializeToElement(""),
                    value => value.ValueKind == JsonValueKind.String)
                {
                    StartupDefault = (Func<string, JsonElement>)(data =>
                        JsonSerializer.SerializeToElement(Path.Combine(data, "example")))
                }
            ]
        };
        (Request() with { Modules = new ModuleCatalog([module]) }).Run(new StringWriter());

        var config = Load(Path.Combine(ConfigDirectory, "example.json"));
        Assert.Equal(7, config.GetValue<int>("Example:Nested:Count"));
        Assert.Equal(Path.Combine(Path.GetFullPath(DataDirectory), "example"), config["Example:Nested:Directory"]);
        var modules = Bind<BackendConfiguration>(BackendPath, BackendConfiguration.SectionName).Modules;
        Assert.Equal(new[] { "example" }, modules.Keys);
        Assert.True(modules["example"]);
        Assert.False(File.Exists(ForumPath));
        Assert.False(File.Exists(MarkdownViewerPath));
    }

    [Fact]
    public void Run_EmptyCatalogDoesNotGenerateOptionalModules()
    {
        (Request() with { Modules = ModuleCatalog.Empty }).Run(new StringWriter());

        Assert.Empty(Section(BackendPath, "Backend").GetProperty("Modules").EnumerateObject());
        Assert.False(File.Exists(ForumPath));
        Assert.False(File.Exists(MarkdownViewerPath));
    }

    [Fact]
    public void Run_ModuleWithoutConfigurationFieldsGeneratesAnEmptyConfigurationFile()
    {
        const string file = "empty.json";
        var module = new ModuleDescriptor("example", "Example") { ConfigurationFiles = [file] };

        (Request() with { Modules = new ModuleCatalog([module]) }).Run(TextWriter.Null);

        using var configuration = JsonDocument.Parse(File.ReadAllText(Path.Combine(ConfigDirectory, file)));
        Assert.Empty(configuration.RootElement.EnumerateObject());
    }

    [Fact]
    public void Run_InvalidModuleStartupDefaultFailsBeforeWriting()
    {
        var field = new ModuleConfigurationField("example.json", "Example:Count",
            JsonSerializer.SerializeToElement(7), value => value.ValueKind == JsonValueKind.Number)
        {
            StartupDefault = (Func<string, JsonElement>)(_ => JsonSerializer.SerializeToElement("invalid"))
        };
        var module = new ModuleDescriptor("example", "Example")
        {
            ConfigurationFiles = ["example.json"],
            ConfigurationFields = [field]
        };

        var error = Assert.Throws<InvalidOperationException>(() =>
            (Request() with { Modules = new ModuleCatalog([module]) }).Run(new StringWriter()));
        Assert.Contains("Example:Count", error.Message);
        Assert.False(File.Exists(SecurityPath));
        Assert.False(File.Exists(CertificatePath));
    }

    [Theory]
    [InlineData("""{"password":"exposed"}""")]
    [InlineData("""{"nested":{"apiKey":"exposed"}}""")]
    [InlineData("""[{"nested":{"token":"exposed"}}]""")]
    public void Run_RejectsSensitiveValuesProducedByModuleStartupDefaults(string startupJson)
    {
        string? factoryDataDirectory = null;
        string relativeDataDirectory = Path.Combine(
            Path.GetRelativePath(Environment.CurrentDirectory, _root),
            "nested",
            "..",
            "data");
        var field = new ModuleConfigurationField("example.json", "Example:Options",
            JsonSerializer.SerializeToElement(new { Enabled = true }), _ => true)
        {
            StartupDefault = (Func<string, JsonElement>)(data =>
            {
                factoryDataDirectory = data;
                return JsonSerializer.Deserialize<JsonElement>(startupJson);
            })
        };
        var module = new ModuleDescriptor("example", "Example")
        {
            ConfigurationFiles = ["example.json"],
            ConfigurationFields = [field]
        };
        using var output = new StringWriter();

        var error = Assert.Throws<InvalidOperationException>(() =>
            (Request() with
            {
                DataDirectory = relativeDataDirectory,
                Modules = new ModuleCatalog([module])
            }).Run(output));

        Assert.Contains("Invalid startup default for 'Example:Options'", error.Message);
        Assert.Contains("..", relativeDataDirectory);
        Assert.Equal(Path.GetFullPath(relativeDataDirectory), factoryDataDirectory);
        Assert.False(Directory.Exists(ConfigDirectory));
        Assert.False(Directory.Exists(DataDirectory));
        Assert.Empty(output.ToString());
    }

    [Fact]
    public void Run_ModuleFileConflictingWithCoreFailsBeforeWriting()
    {
        var module = new ModuleDescriptor("example", "Example") { ConfigurationFiles = ["backend.json"] };

        Assert.Throws<InvalidOperationException>(() =>
            (Request() with { Modules = new ModuleCatalog([module]) }).Run(new StringWriter()));
        Assert.False(File.Exists(SecurityPath));
        Assert.False(File.Exists(CertificatePath));
    }

    [Fact]
    public void Run_ConflictingNestedFieldsFailBeforeWriting()
    {
        var module = new ModuleDescriptor("example", "Example")
        {
            ConfigurationFiles = ["example.json"],
            ConfigurationFields =
            [
                new("example.json", "Example:Value", JsonSerializer.SerializeToElement("text"),
                    value => value.ValueKind == JsonValueKind.String),
                new("example.json", "example:value:Child", JsonSerializer.SerializeToElement(true),
                    value => value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            ]
        };

        Assert.Throws<InvalidOperationException>(() =>
            (Request() with { Modules = new ModuleCatalog([module]) }).Run(new StringWriter()));
        Assert.False(File.Exists(SecurityPath));
    }

    [Fact]
    public void Run_ConflictingNestedFieldsFailBeforeWritingWhenAncestorComesLater()
    {
        var module = new ModuleDescriptor("example", "Example")
        {
            ConfigurationFiles = ["example.json"],
            ConfigurationFields =
            [
                new("example.json", "Example:Value:Child", JsonSerializer.SerializeToElement(true),
                    value => value.ValueKind is JsonValueKind.True or JsonValueKind.False),
                new("example.json", "Example:Value", JsonSerializer.SerializeToElement("text"),
                    value => value.ValueKind == JsonValueKind.String)
            ]
        };

        Assert.Throws<InvalidOperationException>(() =>
            (Request() with { Modules = new ModuleCatalog([module]) }).Run(new StringWriter()));
        Assert.False(File.Exists(SecurityPath));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Run_ConflictingObjectFieldsFailBeforeWriting(bool parentFirst)
    {
        var parent = new ModuleConfigurationField("example.json", "Example:Options",
            JsonSerializer.SerializeToElement(new { }),
            value => value.ValueKind == JsonValueKind.Object && !value.EnumerateObject().Any());
        var child = new ModuleConfigurationField("example.json", "Example:Options:Enabled",
            JsonSerializer.SerializeToElement(true),
            value => value.ValueKind is JsonValueKind.True or JsonValueKind.False);
        Assert.True(parent.Accepts(parent.DefaultValue));
        Assert.False(parent.Accepts(JsonSerializer.SerializeToElement(new { Enabled = true })));
        var module = new ModuleDescriptor("example", "Example")
        {
            ConfigurationFiles = ["example.json"],
            ConfigurationFields = parentFirst ? [parent, child] : [child, parent]
        };

        var error = Assert.Throws<InvalidOperationException>(() =>
            (Request() with { Modules = new ModuleCatalog([module]) }).Run(new StringWriter()));
        Assert.Contains("Conflicting configuration fields", error.Message);
        Assert.Contains("Example:Options", error.Message);
        Assert.Contains("Example:Options:Enabled", error.Message);
        Assert.False(File.Exists(SecurityPath));
        Assert.False(File.Exists(CertificatePath));
        Assert.False(File.Exists(Path.Combine(ConfigDirectory, "example.json")));
    }

    [Fact]
    public void Command_Create_WritesTheFrontendUrl()
    {
        var root = new RootCommand().AddStartupCommands(WebToolsModules.Catalog);

        int exitCode = root.Parse([
            "startup", "create",
            "--data-directory", DataDirectory,
            "--config-directory", ConfigDirectory,
            "--frontend-url", "https://example.com/"
        ]).Invoke();

        Assert.Equal(0, exitCode);
        Assert.Equal("https://example.com/", Load(FrontendPath)["Frontend:Url"]);
    }

    [Fact]
    public void Command_Create_TracksOnlyGeneratedBackendConfiguration()
    {
        var root = new RootCommand().AddStartupCommands(WebToolsModules.Catalog);

        int exitCode = root.Parse([
            "startup", "create",
            "--data-directory", DataDirectory,
            "--config-directory", ConfigDirectory,
            "--track-generated-backend-configuration"
        ]).Invoke();

        Assert.Equal(0, exitCode);
        Assert.Equal(File.ReadAllBytes(DatabasePath), File.ReadAllBytes(Path.Combine(ConfigDirectory, ".helm-database.json")));
        Assert.Equal(File.ReadAllBytes(CachingPath), File.ReadAllBytes(Path.Combine(ConfigDirectory, ".helm-caching.json")));
        Assert.Equal(2, Directory.GetFiles(ConfigDirectory, ".helm-*").Length);
        Assert.Empty(Directory.GetFiles(ConfigDirectory, "*.tmp"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Run_TrackingDoesNotClaimExistingOrReplacedConfiguration(bool force)
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(DatabasePath, "custom database");
        File.WriteAllText(CachingPath, "custom caching");

        (Request(force: force, skipExisting: !force) with { TrackGeneratedBackendConfiguration = true })
            .Run(TextWriter.Null);

        Assert.False(File.Exists(Path.Combine(ConfigDirectory, ".helm-database.json")));
        Assert.False(File.Exists(Path.Combine(ConfigDirectory, ".helm-caching.json")));
        if (!force)
        {
            Assert.Equal("custom database", File.ReadAllText(DatabasePath));
            Assert.Equal("custom caching", File.ReadAllText(CachingPath));
        }
    }

    [Theory]
    [InlineData("database.json")]
    [InlineData("caching.json")]
    public void Run_TrackingRetriesMatchingSnapshotWithoutReplacingIt(string file)
    {
        var request = Request(skipExisting: true) with { TrackGeneratedBackendConfiguration = true };
        var path = Path.Combine(ConfigDirectory, file);
        var snapshot = Path.Combine(ConfigDirectory, $".helm-{file}");
        Directory.CreateDirectory(ConfigDirectory);
        var content = request.Plan.Single(step => step.Artifact.ConfigurationPath == path).Artifact.Render().Content;
        File.WriteAllText(snapshot, content);

        request.Run(TextWriter.Null);

        Assert.Equal(File.ReadAllBytes(snapshot), File.ReadAllBytes(path));
        Assert.Equal(content, File.ReadAllText(snapshot));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("custom snapshot")]
    public void Execute_TrackingRejectsIncompleteOrDifferentSnapshot(string existing)
    {
        Directory.CreateDirectory(ConfigDirectory);
        var snapshot = Path.Combine(ConfigDirectory, ".helm-database.json");
        File.WriteAllText(snapshot, existing);
        var artifact = new StartupArtifact(DatabasePath, [DatabasePath], () => new StartupRendering("""{"value":"é"}""", []));

        Assert.Throws<IOException>(() =>
            new StartupPlanStep(artifact, StartupArtifactAction.Generate).Execute(TextWriter.Null, true));

        Assert.Equal(existing, File.ReadAllText(snapshot));
        Assert.False(File.Exists(DatabasePath));
    }

    [Fact]
    public void Execute_TrackingDoesNotOverwriteTargetCreatedAfterPlanning()
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(DatabasePath, "custom database");
        var artifact = new StartupArtifact(DatabasePath, [DatabasePath], () => new StartupRendering("{}", []));

        Assert.Throws<IOException>(() =>
            new StartupPlanStep(artifact, StartupArtifactAction.Generate).Execute(TextWriter.Null, true));

        Assert.Equal("custom database", File.ReadAllText(DatabasePath));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(ConfigDirectory, ".helm-database.json")));
        Assert.Empty(Directory.GetFiles(ConfigDirectory, "*.tmp"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Run_TrackingPreservesSnapshotsForSkippedOrReplacedFiles(bool force)
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(DatabasePath, "custom database");
        var snapshot = Path.Combine(ConfigDirectory, ".helm-database.json");
        File.WriteAllText(snapshot, "previous snapshot");

        (Request(force: force, skipExisting: !force) with { TrackGeneratedBackendConfiguration = true })
            .Run(TextWriter.Null);

        Assert.Equal("previous snapshot", File.ReadAllText(snapshot));
        if (!force)
        {
            Assert.Equal("custom database", File.ReadAllText(DatabasePath));
        }
    }

    [Fact]
    public void Execute_TrackingRejectsSnapshotDirectory()
    {
        var snapshot = Path.Combine(ConfigDirectory, ".helm-database.json");
        Directory.CreateDirectory(snapshot);
        var artifact = new StartupArtifact(DatabasePath, [DatabasePath], () => new StartupRendering("{}", []));

        var error = Record.Exception(() =>
            new StartupPlanStep(artifact, StartupArtifactAction.Generate).Execute(TextWriter.Null, true));

        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.True(Directory.Exists(snapshot));
        Assert.False(File.Exists(DatabasePath));
        Assert.Empty(Directory.GetFiles(ConfigDirectory, "*.tmp"));
    }

    [Fact]
    public void Execute_TrackingRejectsSnapshotSymbolicLink()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        Directory.CreateDirectory(ConfigDirectory);
        var existing = Path.Combine(ConfigDirectory, "existing.json");
        var snapshot = Path.Combine(ConfigDirectory, ".helm-database.json");
        File.WriteAllText(existing, "{}");
        File.CreateSymbolicLink(snapshot, existing);
        var artifact = new StartupArtifact(DatabasePath, [DatabasePath], () => new StartupRendering("{}", []));

        Assert.Throws<IOException>(() =>
            new StartupPlanStep(artifact, StartupArtifactAction.Generate).Execute(TextWriter.Null, true));

        Assert.Equal("{}", File.ReadAllText(existing));
        Assert.False(File.Exists(DatabasePath));
    }

    [Fact]
    public void Run_TrackingSkipsPartialTargetWithoutClaimingIt()
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(DatabasePath, "{");

        (Request(skipExisting: true) with { TrackGeneratedBackendConfiguration = true }).Run(TextWriter.Null);

        Assert.Equal("{", File.ReadAllText(DatabasePath));
        Assert.False(File.Exists(Path.Combine(ConfigDirectory, ".helm-database.json")));
        Assert.Equal(File.ReadAllBytes(CachingPath), File.ReadAllBytes(Path.Combine(ConfigDirectory, ".helm-caching.json")));
    }

    [Fact]
    public void Run_TrackingPreservesPartialTargetAndCompletedSnapshotOnRetry()
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(DatabasePath, "{");
        var snapshot = Path.Combine(ConfigDirectory, ".helm-database.json");
        File.WriteAllText(snapshot, """{"complete":true}""");

        (Request(skipExisting: true) with { TrackGeneratedBackendConfiguration = true }).Run(TextWriter.Null);

        Assert.Equal("{", File.ReadAllText(DatabasePath));
        Assert.Equal("""{"complete":true}""", File.ReadAllText(snapshot));
        Assert.NotEqual(File.ReadAllBytes(DatabasePath), File.ReadAllBytes(snapshot));
    }

    [Fact]
    public void Run_PrintsFilesAndAuthenticatorUris()
    {
        var writer = new StringWriter();

        Request().Run(writer);

        string text = writer.ToString();
        Assert.Contains(SecurityPath, text);
        Assert.Contains(DatabasePath, text);
        Assert.Contains(BackendPath, text);
        Assert.Contains(AppSettingsPath, text);
        Assert.Contains(MarkdownViewerPath, text);
        Assert.Contains("otpauth://totp/", text);
        Assert.Contains(":developer?", text);
    }

    [Fact]
    public void Run_ExistingFilesWithoutForce_ThrowsAndWritesNothingNew()
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(BackendPath, "{}");

        Assert.Throws<IOException>(() => Request().Run(new StringWriter()));

        Assert.False(File.Exists(SecurityPath));
        Assert.False(File.Exists(CertificatePath));
        Assert.False(File.Exists(DatabasePath));
        Assert.Equal("{}", File.ReadAllText(BackendPath));
    }

    [Theory]
    [InlineData(0, false, false, StartupArtifactAction.Generate)]
    [InlineData(0, false, true, StartupArtifactAction.Generate)]
    [InlineData(0, true, false, StartupArtifactAction.Generate)]
    [InlineData(0, true, true, StartupArtifactAction.Generate)]
    [InlineData(1, false, false, StartupArtifactAction.Conflict)]
    [InlineData(1, false, true, StartupArtifactAction.Conflict)]
    [InlineData(1, true, false, StartupArtifactAction.Replace)]
    [InlineData(1, true, true, StartupArtifactAction.Replace)]
    [InlineData(2, false, false, StartupArtifactAction.Conflict)]
    [InlineData(2, false, true, StartupArtifactAction.Skip)]
    [InlineData(2, true, false, StartupArtifactAction.Replace)]
    [InlineData(2, true, true, StartupArtifactAction.Replace)]
    public void PlanAction_AccountsForAllOwnedFiles(int present, bool force, bool skipExisting, StartupArtifactAction expected)
    {
        Directory.CreateDirectory(_root);
        var paths = new[] { Path.Combine(_root, "first.json"), Path.Combine(_root, "second.json") };
        foreach (var path in paths.Take(present))
        {
            File.WriteAllText(path, "{}");
        }

        var artifact = new StartupArtifact(paths[0], paths, () => throw new InvalidOperationException());

        Assert.Equal(expected, artifact.PlanAction(force, skipExisting));
    }

    [Fact]
    public void PlanAction_SecondaryOwnedFileAloneConflictsWhenSkipping()
    {
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(CertificatePath, "orphaned certificate");
        var security = Request(skipExisting: true).Plan
            .Single(step => step.Artifact.ConfigurationPath == SecurityPath);

        Assert.Equal(StartupArtifactAction.Conflict, security.Action);
        Assert.Equal("orphaned certificate", File.ReadAllText(CertificatePath));
        Assert.False(File.Exists(SecurityPath));
    }

    [Fact]
    public void Execute_SkipDoesNotRenderAndReplaceTruncatesExistingContent()
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(BackendPath, """{"old":"long content"}""");
        var renderCount = 0;
        var artifact = new StartupArtifact(BackendPath, [BackendPath], () =>
        {
            renderCount++;
            return new StartupRendering("{}", ["rendered"]);
        });
        var output = new StringWriter();

        new StartupPlanStep(artifact, StartupArtifactAction.Skip).Execute(output);
        Assert.Equal(0, renderCount);
        Assert.Equal("""{"old":"long content"}""", File.ReadAllText(BackendPath));
        Assert.Contains($"Skipped (already exists): {BackendPath}", output.ToString());

        new StartupPlanStep(artifact, StartupArtifactAction.Replace).Execute(output);
        Assert.Equal(1, renderCount);
        Assert.Equal("{}", File.ReadAllText(BackendPath));
        Assert.Contains($"Created: {BackendPath}", output.ToString());
        Assert.Contains("rendered", output.ToString());
    }

    [Fact]
    public void Run_MultipleConflictsAreReportedBeforeAnyFilesAreGenerated()
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(BackendPath, "old backend");
        File.WriteAllText(FrontendPath, "old frontend");

        var exception = Assert.Throws<IOException>(() => Request().Run(TextWriter.Null));

        Assert.Contains(BackendPath, exception.Message);
        Assert.Contains(FrontendPath, exception.Message);
        Assert.Contains("--force", exception.Message);
        Assert.Contains("--skip-existing", exception.Message);
        Assert.Equal("old backend", File.ReadAllText(BackendPath));
        Assert.Equal("old frontend", File.ReadAllText(FrontendPath));
        Assert.False(File.Exists(SecurityPath));
        Assert.False(File.Exists(CertificatePath));
    }

    [Fact]
    public void Run_CompleteSecurityConflictReportsBothOwnedFilesAndPreservesThem()
    {
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(SecurityPath, "existing security");
        File.WriteAllText(CertificatePath, "existing certificate");
        using var output = new StringWriter();

        var error = Assert.Throws<IOException>(() => Request().Run(output));

        Assert.Contains(SecurityPath, error.Message);
        Assert.Contains(CertificatePath, error.Message);
        Assert.Equal("existing security", File.ReadAllText(SecurityPath));
        Assert.Equal("existing certificate", File.ReadAllText(CertificatePath));
        Assert.False(File.Exists(DatabasePath));
        Assert.Empty(output.ToString());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Run_PartialSecurityArtifactConflictsWithSkipExisting(bool securityExists, bool certificateExists)
    {
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(DataDirectory);
        if (securityExists)
        {
            File.WriteAllText(SecurityPath, "existing security");
        }
        if (certificateExists)
        {
            File.WriteAllText(CertificatePath, "existing certificate");
        }

        var exception = Assert.Throws<IOException>(() => Request(skipExisting: true).Run(TextWriter.Null));

        Assert.Contains(securityExists ? SecurityPath : CertificatePath, exception.Message);
        Assert.False(File.Exists(DatabasePath));
        Assert.Equal(securityExists, File.Exists(SecurityPath));
        Assert.Equal(certificateExists, File.Exists(CertificatePath));
        Assert.Equal(securityExists ? "existing security" : "existing certificate",
            File.ReadAllText(securityExists ? SecurityPath : CertificatePath));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Run_ForceReplacesPartialSecurityArtifact(bool securityExists, bool skipExisting)
    {
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(securityExists ? SecurityPath : CertificatePath, "old");

        var request = Request(force: true, skipExisting: skipExisting);
        Assert.Equal(StartupArtifactAction.Replace,
            request.Plan.Single(step => step.Artifact.ConfigurationPath == SecurityPath).Action);
        request.Run(TextWriter.Null);

        Assert.NotEqual("old", File.ReadAllText(SecurityPath));
        using var certificate = CertificatePath.LoadCertificate(Password);
        Assert.True(certificate.HasPrivateKey);
    }

    [Fact]
    public void Run_ExistingFilesWithForce_Replaces()
    {
        Request().Run(new StringWriter());
        string first = File.ReadAllText(SecurityPath);

        Request(force: true).Run(new StringWriter());

        Assert.NotEqual(first, File.ReadAllText(SecurityPath));
    }

    [Fact]
    public void Run_ForceTakesPrecedenceOverSkipForCompleteArtifacts()
    {
        Request().Run(TextWriter.Null);
        string originalSecurity = File.ReadAllText(SecurityPath);
        using var originalCertificate = CertificatePath.LoadCertificate(Password);
        string originalThumbprint = originalCertificate.Thumbprint;
        File.WriteAllText(BackendPath, "old backend");
        File.Delete(DatabasePath);
        var output = new StringWriter();
        var request = Request(force: true, skipExisting: true);

        Assert.Equal(StartupArtifactAction.Replace,
            request.Plan.Single(step => step.Artifact.ConfigurationPath == SecurityPath).Action);
        Assert.Equal(StartupArtifactAction.Generate,
            request.Plan.Single(step => step.Artifact.ConfigurationPath == DatabasePath).Action);
        request.Run(output);

        Assert.NotEqual(originalSecurity, File.ReadAllText(SecurityPath));
        Assert.NotEqual("old backend", File.ReadAllText(BackendPath));
        Assert.True(File.Exists(DatabasePath));
        using var replacement = CertificatePath.LoadCertificate(Password);
        Assert.NotEqual(originalThumbprint, replacement.Thumbprint);
        Assert.Contains($"Created: {SecurityPath}", output.ToString());
        Assert.DoesNotContain("Skipped", output.ToString());
    }

    [Fact]
    public void Run_ForceWritesExistingFilesInPlace()
    {
        Request().Run(new StringWriter());
        using var security = new FileStream(SecurityPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var certificate = new FileStream(CertificatePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        string original = File.ReadAllText(SecurityPath);

        Request(force: true).Run(new StringWriter());

        using var reader = new StreamReader(security);
        Assert.Equal(File.ReadAllText(SecurityPath), reader.ReadToEnd());
        Assert.NotEqual(original, File.ReadAllText(SecurityPath));
        using var copiedCertificate = new MemoryStream();
        certificate.CopyTo(copiedCertificate);
        Assert.Equal(File.ReadAllBytes(CertificatePath), copiedCertificate.ToArray());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void Run_DirectoryAtFilePathFailsBeforeGeneratingAnything(bool force, bool skipExisting)
    {
        Directory.CreateDirectory(BackendPath);
        File.WriteAllText(Path.Combine(BackendPath, "preserved"), "keep");

        var exception = Assert.Throws<IOException>(() => Request(force, skipExisting).Run(new StringWriter()));

        Assert.Contains(BackendPath, exception.Message);
        Assert.False(File.Exists(SecurityPath));
        Assert.False(File.Exists(CertificatePath));
        Assert.Equal("keep", File.ReadAllText(Path.Combine(BackendPath, "preserved")));
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    public void Run_DirectoryAtCertificateOwnedPathFailsBeforeGeneratingAnything(
        bool force, bool skipExisting, bool securityExists)
    {
        Directory.CreateDirectory(CertificatePath);
        if (securityExists)
        {
            Directory.CreateDirectory(ConfigDirectory);
            File.WriteAllText(SecurityPath, "existing security");
        }

        var exception = Assert.Throws<IOException>(() => Request(force, skipExisting).Run(TextWriter.Null));

        Assert.Contains(CertificatePath, exception.Message);
        Assert.False(File.Exists(DatabasePath));
        Assert.True(Directory.Exists(CertificatePath));
        Assert.Equal(securityExists, File.Exists(SecurityPath));
        if (securityExists)
        {
            Assert.Equal("existing security", File.ReadAllText(SecurityPath));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void Run_DirectoryAtSecurityOwnedPathFailsBeforeGeneratingAnything(bool force, bool skipExisting)
    {
        Directory.CreateDirectory(SecurityPath);
        File.WriteAllText(Path.Combine(SecurityPath, "preserved"), "keep");
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(CertificatePath, "existing certificate");
        using var output = new StringWriter();

        var error = Assert.Throws<IOException>(() => Request(force, skipExisting).Run(output));

        Assert.Contains(SecurityPath, error.Message);
        Assert.Contains("directories", error.Message);
        Assert.Equal("keep", File.ReadAllText(Path.Combine(SecurityPath, "preserved")));
        Assert.Equal("existing certificate", File.ReadAllText(CertificatePath));
        Assert.False(File.Exists(DatabasePath));
        Assert.Empty(output.ToString());
    }

    [Fact]
    public void Run_ExistingFilesWithSkipExisting_KeepsThemAndSucceeds()
    {
        Request().Run(new StringWriter());
        string security = File.ReadAllText(SecurityPath);
        var writer = new StringWriter();

        Request(skipExisting: true).Run(writer);

        Assert.Equal(security, File.ReadAllText(SecurityPath));
        Assert.Contains("Skipped", writer.ToString());
    }

    [Fact]
    public void Run_SkipExistingGeneratesOnlyTheMissingFiles()
    {
        Request().Run(new StringWriter());
        File.Delete(DatabasePath);
        string security = File.ReadAllText(SecurityPath);

        Request(skipExisting: true).Run(new StringWriter());

        Assert.True(File.Exists(DatabasePath));
        Assert.Equal(security, File.ReadAllText(SecurityPath));
    }

    [Fact]
    public void Run_SkipExistingPreservesBothSecurityFilesAndGeneratesMissingFiles()
    {
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(SecurityPath, "preserved security");
        File.WriteAllText(CertificatePath, "preserved certificate");
        var output = new StringWriter();

        Request(skipExisting: true).Run(output);

        Assert.Equal("preserved security", File.ReadAllText(SecurityPath));
        Assert.Equal("preserved certificate", File.ReadAllText(CertificatePath));
        Assert.True(File.Exists(DatabasePath));
        Assert.Contains($"Skipped (already exists): {SecurityPath}", output.ToString());
        Assert.Contains($"Created: {DatabasePath}", output.ToString());
        Assert.DoesNotContain("Authenticator URI", output.ToString());
    }

    [Fact]
    public void Run_SkipExistingWithOnlyTheCertificatePresent_Throws()
    {
        Request().Run(new StringWriter());
        File.Delete(SecurityPath);
        string certificate = File.ReadAllText(CertificatePath);

        var exception = Assert.Throws<IOException>(() => Request(skipExisting: true).Run(new StringWriter()));

        Assert.Contains(CertificatePath, exception.Message);
        Assert.Equal(certificate, File.ReadAllText(CertificatePath));
        Assert.False(File.Exists(SecurityPath));
    }

    [Fact]
    public void Command_Create_GeneratesFilesWithRandomPassword()
    {
        var root = new RootCommand().AddStartupCommands(WebToolsModules.Catalog);

        int exitCode = root.Parse([
            "startup", "create",
            "--data-directory", DataDirectory,
            "--config-directory", ConfigDirectory,
            "--email-confirmation"
        ]).Invoke();

        Assert.Equal(0, exitCode);
        var security = Section(SecurityPath, "Security");
        string password = security.GetProperty("DataProtection").GetProperty("CertificatePassword").GetString()!;
        Assert.Equal(32, password.Length);
        Assert.True(security.GetProperty("EmailConfirmation").GetBoolean());
        using var certificate = CertificatePath.LoadCertificate(password);
        Assert.True(certificate.HasPrivateKey);
    }

    [Fact]
    public void Command_Create_SecondRunWithSkipExistingSucceeds()
    {
        var root = new RootCommand().AddStartupCommands(WebToolsModules.Catalog);
        string[] arguments =
        [
            "startup", "create",
            "--data-directory", DataDirectory,
            "--config-directory", ConfigDirectory,
            "--skip-existing"
        ];

        Assert.Equal(0, root.Parse(arguments).Invoke());
        Assert.Equal(0, root.Parse(arguments).Invoke());
    }

    [Fact]
    public void Plan_SecurityOwnsBothConfigurationAndCertificate()
    {
        var plan = Request().Plan;
        var security = Assert.Single(plan, step => step.Artifact.ConfigurationPath == SecurityPath);

        Assert.Equal(new[] { SecurityPath, CertificatePath }, security.Artifact.OwnedPaths);
        Assert.Equal(StartupArtifactAction.Generate, security.Action);
        Assert.All(plan, step => Assert.Equal(StartupArtifactAction.Generate, step.Action));
    }

    [Theory]
    [InlineData(false, StartupArtifactAction.Conflict)]
    [InlineData(true, StartupArtifactAction.Replace)]
    public void Plan_ExistingSingleFileHonorsForce(bool force, StartupArtifactAction expected)
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(BackendPath, "old");

        var plan = Request(force: force).Plan;

        Assert.Equal(expected, plan.Single(step => step.Artifact.ConfigurationPath == BackendPath).Action);
        Assert.Equal(StartupArtifactAction.Generate, plan.Single(step => step.Artifact.ConfigurationPath == DatabasePath).Action);
        Assert.Equal("old", File.ReadAllText(BackendPath));
    }

    [Fact]
    public void Plan_SkipExistingSkipsOnlyCompleteArtifacts()
    {
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(SecurityPath, "security");
        File.WriteAllText(CertificatePath, "certificate");
        File.WriteAllText(BackendPath, "backend");

        var plan = Request(skipExisting: true).Plan;

        Assert.Equal(StartupArtifactAction.Skip, plan.Single(step => step.Artifact.ConfigurationPath == SecurityPath).Action);
        Assert.Equal(StartupArtifactAction.Skip, plan.Single(step => step.Artifact.ConfigurationPath == BackendPath).Action);
        Assert.Equal(StartupArtifactAction.Generate, plan.Single(step => step.Artifact.ConfigurationPath == DatabasePath).Action);
    }

    [Fact]
    public void Run_ReportsEveryDirectoryAtOwnedPathsBeforeConflicts()
    {
        Directory.CreateDirectory(CertificatePath);
        Directory.CreateDirectory(BackendPath);
        File.WriteAllText(SecurityPath, "existing");

        var error = Assert.Throws<IOException>(() => Request().Run(TextWriter.Null));

        Assert.Contains(CertificatePath, error.Message);
        Assert.Contains(BackendPath, error.Message);
        Assert.Contains("directories", error.Message);
        Assert.Equal("existing", File.ReadAllText(SecurityPath));
        Assert.False(File.Exists(DatabasePath));
    }

    [Fact]
    public void Run_ReportsOnlyExistingPathsForPartialSecurityConflict()
    {
        Directory.CreateDirectory(DataDirectory);
        File.WriteAllText(CertificatePath, "orphan");

        var error = Assert.Throws<IOException>(() => Request(skipExisting: true).Run(TextWriter.Null));

        Assert.Contains(CertificatePath, error.Message);
        Assert.DoesNotContain(SecurityPath, error.Message);
        Assert.Equal("orphan", File.ReadAllText(CertificatePath));
        Assert.False(File.Exists(DatabasePath));
    }

    [Fact]
    public void Run_ConflictPreventsSkippingAndGeneratingOtherArtifacts()
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(SecurityPath, "security");
        File.WriteAllText(BackendPath, "backend");
        using var output = new StringWriter();

        Assert.Throws<IOException>(() => Request(skipExisting: true).Run(output));

        Assert.Empty(output.ToString());
        Assert.False(File.Exists(DatabasePath));
        Assert.Equal("security", File.ReadAllText(SecurityPath));
        Assert.Equal("backend", File.ReadAllText(BackendPath));
        Assert.False(File.Exists(CertificatePath));
    }

    [Fact]
    public void Execute_GenerateDoesNotOverwriteAnExistingFile()
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(BackendPath, "old");
        var artifact = new StartupArtifact(BackendPath, [BackendPath], () => new StartupRendering("{}", []));
        using var output = new StringWriter();

        Assert.Throws<IOException>(() => new StartupPlanStep(artifact, StartupArtifactAction.Generate).Execute(output));

        Assert.Equal("old", File.ReadAllText(BackendPath));
        Assert.Empty(output.ToString());
    }

    [Fact]
    public void Execute_ReplaceValidatesBeforeOverwriting()
    {
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(BackendPath, "old");
        var artifact = new StartupArtifact(BackendPath, [BackendPath], () => new StartupRendering("{", []));
        using var output = new StringWriter();

        Assert.ThrowsAny<JsonException>(() => new StartupPlanStep(artifact, StartupArtifactAction.Replace).Execute(output));

        Assert.Equal("old", File.ReadAllText(BackendPath));
        Assert.Empty(output.ToString());
    }

    [Fact]
    public void Execute_SkipDoesNotRenderEvenIfRenderingWouldFail()
    {
        var artifact = new StartupArtifact(BackendPath, [BackendPath],
            () => throw new InvalidOperationException("must not render"));
        using var output = new StringWriter();

        new StartupPlanStep(artifact, StartupArtifactAction.Skip).Execute(output);

        Assert.Contains($"Skipped (already exists): {BackendPath}", output.ToString());
        Assert.False(Directory.Exists(ConfigDirectory));
    }

    [Fact]
    public void Execute_GenerateWritesMessagesAfterCreatedLine()
    {
        var artifact = new StartupArtifact(BackendPath, [BackendPath],
            () => new StartupRendering("{}", ["first", "second"]));
        using var output = new StringWriter();

        new StartupPlanStep(artifact, StartupArtifactAction.Generate).Execute(output);

        Assert.Equal(new[] { $"Created: {BackendPath}", "first", "second" },
            output.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Equal("{}", File.ReadAllText(BackendPath));
    }

    [Fact]
    public void PlanAction_EmptyOwnedPathsGeneratesWithoutRendering()
    {
        var artifact = new StartupArtifact(BackendPath, [], () => throw new InvalidOperationException());

        Assert.Equal(StartupArtifactAction.Generate, artifact.PlanAction(force: true, skipExisting: true));
    }

    [Theory]
    [InlineData(false, false, StartupArtifactAction.Conflict)]
    [InlineData(false, true, StartupArtifactAction.Conflict)]
    [InlineData(true, false, StartupArtifactAction.Replace)]
    [InlineData(true, true, StartupArtifactAction.Replace)]
    public void PlanAction_NoncontiguousOwnedFilesRequireTheWholeArtifact(
        bool force, bool skipExisting, StartupArtifactAction expected)
    {
        Directory.CreateDirectory(_root);
        string[] paths = [Path.Combine(_root, "first"), Path.Combine(_root, "second"), Path.Combine(_root, "third")];
        File.WriteAllText(paths[0], "first");
        File.WriteAllText(paths[2], "third");
        var artifact = new StartupArtifact(paths[0], paths, () => throw new InvalidOperationException());

        Assert.Equal(expected, artifact.PlanAction(force, skipExisting));
        Assert.Equal("first", File.ReadAllText(paths[0]));
        Assert.False(File.Exists(paths[1]));
        Assert.Equal("third", File.ReadAllText(paths[2]));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Run_ExistingModuleFileHonorsForceAndSkip(bool force, bool skipExisting)
    {
        const string file = "example.json";
        string path = Path.Combine(ConfigDirectory, file);
        Directory.CreateDirectory(ConfigDirectory);
        File.WriteAllText(path, """{"old":true}""");
        var module = new ModuleDescriptor("example", "Example") { ConfigurationFiles = [file] };
        var request = Request(force, skipExisting) with { Modules = new ModuleCatalog([module]) };
        using var output = new StringWriter();

        if (!force && !skipExisting)
        {
            var error = Assert.Throws<IOException>(() => request.Run(output));
            Assert.Contains(path, error.Message);
            Assert.Empty(output.ToString());
            Assert.False(File.Exists(SecurityPath));
        }
        else
        {
            request.Run(output);
            Assert.Contains($"{(force ? "Created" : "Skipped (already exists)")}: {path}", output.ToString());
            Assert.True(File.Exists(SecurityPath));
        }

        Assert.Equal(force ? "{}" : """{"old":true}""", File.ReadAllText(path).Trim());
    }

    [Fact]
    public void Plan_ReevaluatesPartialAndCompleteOwnedPathsWithoutChangingFiles()
    {
        Directory.CreateDirectory(ConfigDirectory);
        Directory.CreateDirectory(DataDirectory);
        var request = Request(skipExisting: true);
        StartupArtifactAction SecurityAction() =>
            request.Plan.Single(step => step.Artifact.ConfigurationPath == SecurityPath).Action;

        Assert.Equal(StartupArtifactAction.Generate, SecurityAction());
        File.WriteAllText(CertificatePath, "certificate");
        Assert.Equal(StartupArtifactAction.Conflict, SecurityAction());
        File.WriteAllText(SecurityPath, "security");
        Assert.Equal(StartupArtifactAction.Skip, SecurityAction());
        Assert.Equal(StartupArtifactAction.Replace,
            (request with { Force = true }).Plan.Single(step => step.Artifact.ConfigurationPath == SecurityPath).Action);
        File.Delete(CertificatePath);
        Assert.Equal(StartupArtifactAction.Conflict, SecurityAction());
        Assert.Equal("security", File.ReadAllText(SecurityPath));
        Assert.False(File.Exists(DatabasePath));
    }

    [Fact]
    public void Run_InvalidModuleCatalogFailsBeforeCreatingArtifacts()
    {
        var module = new ModuleDescriptor("INVALID", "");
        var request = Request() with { Modules = new ModuleCatalog([module]) };

        var error = Assert.Throws<InvalidOperationException>(() => request.Run(TextWriter.Null));

        Assert.Contains("Invalid modules:", error.Message);
        Assert.Contains("INVALID", error.Message);
        Assert.False(Directory.Exists(ConfigDirectory));
        Assert.False(Directory.Exists(DataDirectory));
    }

    [Fact]
    public void Run_ModuleContentMustAlsoSatisfyConfigurationSchema()
    {
        var module = new ModuleDescriptor("example", "Example")
        {
            ConfigurationFiles = ["example.json"],
            ConfigurationFields =
            [
                new("example.json", "Security:TwoFactorRequired", JsonSerializer.SerializeToElement("invalid"),
                    value => value.ValueKind == JsonValueKind.String)
            ]
        };

        Assert.Throws<ConfigurationSchemaException>(() =>
            (Request() with { Modules = new ModuleCatalog([module]) }).Run(TextWriter.Null));

        Assert.False(Directory.Exists(ConfigDirectory));
        Assert.False(Directory.Exists(DataDirectory));
    }

    [Fact]
    public void Run_ModuleFieldsReuseExistingPathCase()
    {
        var module = new ModuleDescriptor("example", "Example")
        {
            ConfigurationFiles = ["example.json", "other.json"],
            ConfigurationFields =
            [
                new("example.json", "Example:Nested:First", JsonSerializer.SerializeToElement(1),
                    value => value.ValueKind == JsonValueKind.Number),
                new("example.json", "example:nested:Second", JsonSerializer.SerializeToElement(2),
                    value => value.ValueKind == JsonValueKind.Number),
                new("other.json", "Other:Enabled", JsonSerializer.SerializeToElement(true),
                    value => value.ValueKind == JsonValueKind.True)
            ]
        };

        (Request() with { Modules = new ModuleCatalog([module]) }).Run(TextWriter.Null);

        var exampleJson = File.ReadAllText(Path.Combine(ConfigDirectory, "example.json"));
        using var document = JsonDocument.Parse(exampleJson);
        JsonProperty example = Assert.Single(document.RootElement.EnumerateObject());
        Assert.True(string.Equals("Example", example.Name, StringComparison.OrdinalIgnoreCase));
        JsonProperty nested = Assert.Single(example.Value.EnumerateObject());
        Assert.True(string.Equals("Nested", nested.Name, StringComparison.OrdinalIgnoreCase));
        JsonProperty[] values = nested.Value.EnumerateObject().ToArray();
        Assert.Equal(2, values.Length);
        JsonProperty first = Assert.Single(values.Where(property =>
            string.Equals("First", property.Name, StringComparison.OrdinalIgnoreCase)));
        JsonProperty second = Assert.Single(values.Where(property =>
            string.Equals("Second", property.Name, StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(1, first.Value.GetInt32());
        Assert.Equal(2, second.Value.GetInt32());
        Assert.True(Load(Path.Combine(ConfigDirectory, "other.json")).GetValue<bool>("Other:Enabled"));
    }

    [Fact]
    public void Run_RequiredModuleIsNotIncludedInOptionalModuleSwitches()
    {
        var modules = new ModuleCatalog([
            new ModuleDescriptor("core", "Core"),
            new ModuleDescriptor("example", "Example")
        ]);

        (Request() with { Modules = modules }).Run(TextWriter.Null);

        var switches = Bind<BackendConfiguration>(BackendPath, BackendConfiguration.SectionName).Modules;
        Assert.DoesNotContain("core", switches.Keys);
        Assert.True(switches["example"]);
    }

    [Theory]
    [InlineData(StartupArtifactAction.Generate)]
    [InlineData(StartupArtifactAction.Replace)]
    public void Execute_RejectsSchemaInvalidContentBeforeWriting(StartupArtifactAction action)
    {
        Directory.CreateDirectory(ConfigDirectory);
        if (action == StartupArtifactAction.Replace)
        {
            File.WriteAllText(BackendPath, "old");
        }
        var artifact = new StartupArtifact(BackendPath, [BackendPath],
            () => new StartupRendering("""{"Security":{"TwoFactorRequired":"invalid"}}""", ["not printed"]));
        using var output = new StringWriter();

        Assert.Throws<ConfigurationSchemaException>(() => new StartupPlanStep(artifact, action).Execute(output));

        Assert.Equal(action == StartupArtifactAction.Replace, File.Exists(BackendPath));
        if (action == StartupArtifactAction.Replace)
        {
            Assert.Equal("old", File.ReadAllText(BackendPath));
        }
        Assert.Empty(output.ToString());
    }

}
