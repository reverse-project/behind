using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common.Configuration;
using Behind.Common.Logging;
using Behind.Common.Modules;
using Behind.Core.Common.Configuration;
using Behind.Core.WebApi.Endpoints;
using Behind.Core.WebApi.MagicLinks;
using Behind.Core.WebApi.Settings;
using Behind.Core.WebApi.WebPush;
using Behind.DatabaseMigrator.WebApi;
using Behind.Forum.WebApi;
using Behind.MarkdownViewer.WebApi;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Behind.Tests.CoreWebApi.Endpoints;

public sealed class SettingsEndpointsTests : IDisposable
{
    private const string SecurityJson =
        """
        {
          "Security": {
            "SecretKey": "totp://YO7XF76XLQKJOMQ4FDAQXAESBI2CVOUL",
            "Jwt": { "Issuer": "Behind Backend", "Audience": "Frontend", "SigningKey": "hpFPS7Uz7BHTSWyZylBbjxnHlAU3FoIa" },
            "Elevation": { "Enabled": true },
            "MagicLink": { "ActualSecret": "uuid://01a19375-e2a2-7b3e-a484-7cc04013c5f6" }
          }
        }
        """;

    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly string _directory = Directory.CreateTempSubdirectory().FullName;
    private readonly ILogger<SettingsEndpoints> _logger = NullLogger<SettingsEndpoints>.Instance;

    public SettingsEndpointsTests()
    {
        File.WriteAllText(PathOf("security.json"), SecurityJson);
        File.WriteAllText(PathOf("backend.json"), """{ "Backend": { "Comments": { "News": true }, "Downloads": { "MaxFileBytes": 100 } } }""");
    }

    public void Dispose() => Directory.Delete(_directory, true);

    private string PathOf(string name) => Path.Combine(_directory, name);

    private ConfigurationFileCatalog Catalog => ConfigurationFileCatalog.For(_directory);

    private static IOptions<SecurityConfiguration> Security(bool readOnly = false) =>
        Options.Create(new SecurityConfiguration(readOnly, None, None, None));

    private JsonNode Read(string name) => JsonNode.Parse(File.ReadAllText(PathOf(name)))!;

    private static SettingsUpdateRequest Update(params (string Path, string Json)[] pairs) =>
        new(pairs.ToDictionary(pair => pair.Path, pair => JsonDocument.Parse(pair.Json).RootElement.Clone()));

    private MagicLinkSecretRotator Rotator(
        out MagicLinkSettingsStore store,
        Option<MagicLinkSettings> settings = default)
    {
        store = new MagicLinkSettingsStore(settings);

        return new MagicLinkSecretRotator(
            store,
            new JsonFileMagicLinkSettingsPersister(new FileInfo(PathOf("security.json"))),
            new FixedTimeProvider(Now),
            Substitute.For<ILogger<MagicLinkSecretRotator>>());
    }

    private static SettingsFieldResponse Field(SettingsResponse response, string file, string path) =>
        response.Files.Single(found => found.Name == file).Fields.Single(field => field.Path == path);

    private async Task<SettingsResponse> Listed(bool readOnly = false) =>
        Assert.IsType<JsonHttpResult<SettingsResponse>>(
            await SettingsEndpoints.Get(Catalog, TestLocales.Embedded, Security(readOnly), new ConfigurationBuilder().Build(), CancellationToken.None)).Value!;

    [Fact]
    public async Task DiscoveryMatchesItsPublishedResponseSchema()
    {
        var response = await Listed();
        Assert.True(JsonSchemas.IsValid("settings-response-1.0.0",
            JsonSerializer.SerializeToNode(response, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
    }

    [Fact]
    public async Task Get_ListsEveryExistingFileAsATab()
    {
        var response = await Listed();

        Assert.Equal(["backend.json", "security.json"], response.Files.Select(file => file.Name));
        Assert.False(response.ReadOnly);
    }

    [Fact]
    public async Task InstalledModuleFieldsRemainEditableWhenModuleIsDisabled()
    {
        File.WriteAllText(PathOf("backend.json"), """{"Backend":{"Modules":{"forum":false}}}""");
        File.WriteAllText(PathOf("forum.json"), "{}");
        File.WriteAllText(PathOf("markdownviewer.json"), "{}");
        var modules = ModuleCatalog.Create([ForumModule.Descriptor]).GetOrElse(ModuleCatalog.Empty);
        var catalog = ConfigurationFileCatalog.For(_directory, modules.ConfigurationFiles,
            modules.Modules.Select(module => module.Key)) with
        {
            ModuleConfigurationFields = [..modules.Modules.SelectMany(module => module.ConfigurationFields)]
        };
        var response = Assert.IsType<JsonHttpResult<SettingsResponse>>(
            await SettingsEndpoints.Get(catalog, TestLocales.Embedded, Security(), new ConfigurationBuilder().Build(), CancellationToken.None)).Value!;
        Assert.Equal("Post", Field(response, "forum.json", "Forum:Moderation").Value);
        Assert.DoesNotContain(response.Files, file => file.Name == MarkdownViewerModule.Descriptor.ConfigurationFiles[0]);
        var result = await SettingsEndpoints.Update("forum.json", Update(("Forum:Moderation", "\"Pre\"")),
            catalog, TestLocales.Embedded, Security(), _logger, CancellationToken.None);
        Assert.IsType<NoContent>(result);
        Assert.Equal("Pre", (string?)Read("forum.json")["Forum"]!["Moderation"]);
    }

    [Fact]
    public async Task DatabaseMigratorFieldsOfferConfiguredConnectionNamesAndProviders()
    {
        File.WriteAllText(PathOf("databasemigrator.json"), "{}");
        var modules = ModuleCatalog.Create([DatabaseMigratorModule.Descriptor]).GetOrElse(ModuleCatalog.Empty);
        var catalog = ConfigurationFileCatalog.For(_directory, modules.ConfigurationFiles,
            modules.Modules.Select(module => module.Key)) with
        {
            ModuleConfigurationFields = [..modules.Modules.SelectMany(module => module.ConfigurationFields)]
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Source"] = "Data Source=private.db",
            ["ConnectionStrings:Target"] = "Host=private-host;Password=private-password",
            ["ConnectionStrings:Empty"] = ""
        }).Build();

        var response = Assert.IsType<JsonHttpResult<SettingsResponse>>(
            await SettingsEndpoints.Get(catalog, TestLocales.Embedded, Security(), configuration, CancellationToken.None)).Value!;
        foreach (var name in new[] { "SourceKey", "TargetKey" })
        {
            Assert.Equal(["Source", "Target"], Field(response, "databasemigrator.json",
                $"DatabaseMigrator:{name}").Options!.Select(option => option.Value));
        }
        foreach (var name in new[] { "SourceProvider", "TargetProvider" })
        {
            Assert.Equal(["Sqlite", "Postgres"], Field(response, "databasemigrator.json",
                $"DatabaseMigrator:{name}").Options!.Select(option => option.Value));
        }
        Assert.DoesNotContain("private", JsonSerializer.Serialize(response));

        var saved = await SettingsEndpoints.Update("databasemigrator.json", Update(
                ("DatabaseMigrator:SourceKey", "\"Source\""),
                ("DatabaseMigrator:TargetKey", "\"Target\""),
                ("DatabaseMigrator:SourceProvider", "\"Sqlite\""),
                ("DatabaseMigrator:TargetProvider", "\"Postgres\"")),
            catalog, TestLocales.Embedded, Security(), _logger, CancellationToken.None);
        Assert.IsType<NoContent>(saved);
        Assert.Equal("Target", (string?)Read("databasemigrator.json")["DatabaseMigrator"]!["TargetKey"]);
        Assert.Equal("Postgres", (string?)Read("databasemigrator.json")["DatabaseMigrator"]!["TargetProvider"]);
        var invalid = await SettingsEndpoints.Update("databasemigrator.json",
            Update(("DatabaseMigrator:TargetProvider", "\"Unknown\"")),
            catalog, TestLocales.Embedded, Security(), _logger, CancellationToken.None);
        Assert.IsType<BadRequest>(invalid);
    }

    [Fact]
    public async Task ModuleFieldOptionsRespectChoicesAndAvailableConnectionNames()
    {
        File.WriteAllText(PathOf("example.json"), """{"custom":{"mode":"second","connection":"primary","plain":"value"}}""");
        var fields = new[]
        {
            new ModuleConfigurationField("EXAMPLE.JSON", "Custom:Mode", JsonSerializer.SerializeToElement("first"), _ => true)
            {
                Choices = Some<IReadOnlyList<string>>(["first", "second"])
            },
            new ModuleConfigurationField("example.json", "Custom:Connection", JsonSerializer.SerializeToElement("primary"), _ => true)
            {
                Choices = Some<IReadOnlyList<string>>(["ignored"]),
                ConnectionStringKeys = true
            },
            new ModuleConfigurationField("example.json", "Custom:Plain", JsonSerializer.SerializeToElement("value"), _ => true)
        };
        var file = new FileInfo(PathOf("example.json"));

        var response = await file.ToSettingsFile([], moduleFields: fields, connectionKeys: ["primary", "archive"]);

        Assert.Equal(["first", "second"], response.Fields.Single(field => field.Path == "custom:mode").Options!.Select(option => option.Value));
        Assert.Equal(["primary", "archive"], response.Fields.Single(field => field.Path == "custom:connection").Options!.Select(option => option.Value));
        Assert.Null(response.Fields.Single(field => field.Path == "custom:plain").Options);

        var withoutConnections = await file.ToSettingsFile([], moduleFields: fields);
        Assert.Empty(withoutConnections.Fields.Single(field => field.Path == "custom:connection").Options!);
    }

    [Fact]
    public async Task UndeclaredFieldsDoNotInheritOptionsFromAnotherFile()
    {
        File.WriteAllText(PathOf("example.json"), """{"Custom":{"Mode":"stored"}}""");
        var fields = new[]
        {
            new ModuleConfigurationField("other.json", "Custom:Mode", JsonSerializer.SerializeToElement("default"), _ => true)
            {
                Choices = Some<IReadOnlyList<string>>(["other"])
            }
        };

        var response = await new FileInfo(PathOf("example.json")).ToSettingsFile([], moduleFields: fields);

        var mode = Assert.Single(response.Fields, field => field.Path == "Custom:Mode");
        Assert.Equal("stored", mode.Value);
        Assert.Null(mode.Options);
    }

    [Fact]
    public async Task Get_ReportsAReadOnlyConfiguration()
    {
        Assert.True((await Listed(readOnly: true)).ReadOnly);
    }

    [Fact]
    public async Task NotificationSettingsAreDiscoverableAndPrivateKeysAreMasked()
    {
        File.WriteAllText(PathOf("backend.json"),
            """{"Backend":{"Notifications":{"WebPush":{"PrivateKey":"private-vapid-key"}}}}""");
        var response = await Listed();
        Assert.Equal("20", Field(response, "backend.json", "Backend:Notifications:PageSize").Value);
        Assert.Equal("false", Field(response, "backend.json", "Backend:Notifications:WebPush:Enabled").Value);
        var secret = Field(response, "backend.json", "Backend:Notifications:WebPush:PrivateKey");
        Assert.True(secret.Sensitive);
        Assert.True(secret.Editable);
        Assert.Equal("generate", secret.Action);
        Assert.DoesNotContain("private-vapid-key", JsonSerializer.Serialize(response));
    }

    [Fact]
    public async Task Update_RejectsNotificationPageSizeAboveItsMaximumWithoutWriting()
    {
        var before = File.ReadAllText(PathOf("backend.json"));

        var invalid = await SettingsEndpoints.Update("backend.json",
            Update(("Backend:Notifications:PageSize", "101")),
            Catalog, TestLocales.Embedded, Security(), _logger, CancellationToken.None);

        Assert.IsType<BadRequest>(invalid);
        Assert.Equal(before, File.ReadAllText(PathOf("backend.json")));
        var valid = await SettingsEndpoints.Update("backend.json",
            Update(("Backend:Notifications:PageSize", "101"), ("Backend:Notifications:MaxPageSize", "101")),
            Catalog, TestLocales.Embedded, Security(), _logger, CancellationToken.None);

        Assert.IsType<NoContent>(valid);
    }

    [Fact]
    public async Task GenerateVapidPairCreatesAndReplacesMatchingKeysWithoutDisclosingPrivateKey()
    {
        File.WriteAllText(PathOf("backend.json"),
            """{"backend":{"notifications":{"webpush":{"Subject":"mailto:admin@example.test","Custom":"keep"}}},"extra":1}""");
        string? previous = null;
        for (var index = 0; index < 2; index++)
        {
            var result = await SettingsEndpoints.Generate("backend.json",
                new SettingsActionRequest("backend:notifications:webpush:privatekey"),
                Catalog, Security(), _logger, CancellationToken.None);
            var response = Assert.IsType<JsonHttpResult<SettingsActionResponse>>(result).Value!;
            var root = Read("backend.json");
            var push = root["backend"]!["notifications"]!["webpush"]!;
            var publicKey = (string)push["PublicKey"]!;
            var privateKey = (string)push["PrivateKey"]!;
            Assert.True(WebPushValidation.VapidKeys(publicKey, privateKey));
            Assert.NotEqual(previous, publicKey);
            Assert.Equal("keep", (string)push["Custom"]!);
            Assert.Equal(1, (int)root["extra"]!);
            Assert.Null(response.OtpUri);
            Assert.DoesNotContain(privateKey, JsonSerializer.Serialize(response));
            var listed = await Listed();
            Assert.DoesNotContain(privateKey, JsonSerializer.Serialize(listed));
            previous = publicKey;
        }
        var before = File.ReadAllText(PathOf("backend.json"));
        var blocked = await SettingsEndpoints.Generate("backend.json",
            new SettingsActionRequest(SettingsAction.VapidKeys.Path), Catalog, Security(true), _logger, CancellationToken.None);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsType<JsonHttpResult<ConfigurationForbiddenResponse>>(blocked).StatusCode);
        Assert.Equal(before, File.ReadAllText(PathOf("backend.json")));
        var update = await SettingsEndpoints.Update("backend.json",
            Update((SettingsAction.VapidKeys.Path, "\"manual-private-value\"")),
            Catalog, TestLocales.Embedded, Security(), _logger, CancellationToken.None);
        Assert.IsType<NoContent>(update);
        Assert.Equal("manual-private-value", (string?)Read("backend.json")["backend"]!["notifications"]!["webpush"]!["PrivateKey"]);
    }

    [Fact]
    public async Task GenerateVapidPairDoesNotPartiallyWriteInvalidConfiguration()
    {
        const string invalid = """{"Backend":{"Notifications":{"PollIntervalSeconds":0}}}""";
        File.WriteAllText(PathOf("backend.json"), invalid);
        var result = await SettingsEndpoints.Generate("backend.json",
            new SettingsActionRequest(SettingsAction.VapidKeys.Path), Catalog, Security(), _logger, CancellationToken.None);
        Assert.IsType<BadRequest>(result);
        Assert.Equal(invalid, File.ReadAllText(PathOf("backend.json")));
    }

    [Fact]
    public async Task Get_MasksEverySensitiveValue()
    {
        var response = await Listed();

        var secret = Field(response, "security.json", "Security:SecretKey");
        var signing = Field(response, "security.json", "Security:Jwt:SigningKey");
        var magic = Field(response, "security.json", "Security:MagicLink:ActualSecret");

        Assert.All([secret, signing, magic], field => Assert.True(field.Sensitive));
        Assert.Equal("totp://YO7XF76XLQKJOMQ4FDAQXAESBI2CVOUL".MaskSensitiveValue(), secret.Value);
        Assert.DoesNotContain("hpFPS7Uz7BHTSWyZylBbjxnHlAU3FoIa", signing.Value);
        Assert.DoesNotContain("01a19375", magic.Value);
        Assert.DoesNotContain("YO7XF76XLQKJOMQ4FDAQXAESBI2CVOUL", JsonSerializer.Serialize(response));
        Assert.DoesNotContain("hpFPS7Uz7BHTSWyZylBbjxnHlAU3FoIa", JsonSerializer.Serialize(response));
    }

    [Fact]
    public async Task Get_ShowsPlainValuesWithTheirTypes()
    {
        var response = await Listed();

        var issuer = Field(response, "security.json", "Security:Jwt:Issuer");
        var enabled = Field(response, "security.json", "Security:Elevation:Enabled");
        var size = Field(response, "backend.json", "Backend:Downloads:MaxFileBytes");

        Assert.Equal(("Behind Backend", "string", false), (issuer.Value, issuer.Type, issuer.Sensitive));
        Assert.Equal(("true", "boolean", false), (enabled.Value, enabled.Type, enabled.Sensitive));
        Assert.Equal(("100", "number", false), (size.Value, size.Type, size.Sensitive));
        Assert.All([issuer, enabled, size], field => Assert.True(field.Editable));
        Assert.All([issuer, enabled, size], field => Assert.Null(field.Action));
    }

    [Fact]
    public async Task Get_ShowsMissingDefaultsArraysAndMaskedConnectionMaps()
    {
        File.WriteAllText(PathOf("frontend.json"), """{"Frontend":{}}""");
        File.WriteAllText(PathOf("database.json"), """{"ConnectionStrings":{"Default":"a-secret-value"}}""");
        var response = await Listed();
        Assert.Equal(SchedulerConfiguration.DefaultTickSeconds.ToString(),
            Field(response, "backend.json", "Backend:Scheduler:TickSeconds").Value);
        Assert.Equal("array", Field(response, "frontend.json", "Frontend:StaticFiles:CompressedMimeTypes").Type);
        var map = Field(response, "database.json", "ConnectionStrings");
        Assert.Equal("object", map.Type);
        Assert.True(map.Sensitive);
        Assert.DoesNotContain("a-secret-value", map.Value);
    }

    [Fact]
    public async Task Update_ModuleSwitchReloadsConfigurationAndPreservesUnknownKeys()
    {
        File.WriteAllText(PathOf("backend.json"), """{"Backend":{"Modules":{"other":true}}}""");
        var catalog = ConfigurationFileCatalog.For(_directory, [], ["forum"]);
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = _directory });
        builder.AddSerilog();
        builder.AddReloadableJsonFile("backend.json", false);
        var configuration = builder.Configuration;
        var availability = new ModuleAvailability(configuration);

        foreach (var enabled in new[] { false, true })
        {
            var reload = ((IConfiguration)configuration).GetReloadToken();
            var result = await SettingsEndpoints.Update(
                "backend.json", Update(("Backend:Modules:forum", enabled ? "true" : "false")), catalog,
                TestLocales.Embedded, Security(), _logger, CancellationToken.None, configuration);

            Assert.IsType<NoContent>(result);
            Assert.Equal(enabled, (bool?)Read("backend.json")["Backend"]!["Modules"]!["forum"]);
            Assert.Equal(enabled, availability.IsEnabled("forum"));
            Assert.True(reload.HasChanged);
            Assert.True((bool?)Read("backend.json")["Backend"]!["Modules"]!["other"]);
            Assert.Equal("Information", configuration["Serilog:MinimumLevel:Default"]);
        }
    }

    [Fact]
    public async Task Update_ModuleSwitchPreservesHigherPriorityConfiguration()
    {
        var catalog = ConfigurationFileCatalog.For(_directory, [], ["forum"]);
        var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = _directory });
        builder.AddSerilog();
        builder.AddReloadableJsonFile("backend.json", false);
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Backend:Modules:forum"] = "true"
        });

        var result = await SettingsEndpoints.Update(
            "backend.json", Update(("Backend:Modules:forum", "false")), catalog,
            TestLocales.Embedded, Security(), _logger, CancellationToken.None, builder.Configuration);

        Assert.IsType<NoContent>(result);
        Assert.False((bool?)Read("backend.json")["Backend"]!["Modules"]!["forum"]);
        Assert.True(new ModuleAvailability(builder.Configuration).IsEnabled("forum"));
    }

    [Fact]
    public async Task Update_ModuleSwitchWithoutFileProviderFailsBeforeWriting()
    {
        var catalog = ConfigurationFileCatalog.For(_directory, [], ["forum"]);
        using var configuration = new ConfigurationManager();
        var original = File.ReadAllText(PathOf("backend.json"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => SettingsEndpoints.Update(
            "backend.json", Update(("Backend:Modules:forum", "false")), catalog,
            TestLocales.Embedded, Security(), _logger, CancellationToken.None, configuration));

        Assert.Equal(original, File.ReadAllText(PathOf("backend.json")));
    }

    [Fact]
    public async Task Get_OffersGenerateAndRotateOnTheSecretsAndLocksTheirValues()
    {
        var response = await Listed();

        Assert.Equal("generate", Field(response, "security.json", "Security:SecretKey").Action);
        Assert.Equal("generate", Field(response, "security.json", "Security:Jwt:SigningKey").Action);
        Assert.Equal("rotate", Field(response, "security.json", "Security:MagicLink:ActualSecret").Action);
        Assert.All(
            response.Files.Single(file => file.Name == "security.json").Fields.Where(field => field.Action is not null),
            field => Assert.False(field.Editable));
    }

    [Fact]
    public async Task Get_OffersGeneratingAMissingDeveloperSecretKey()
    {
        var field = Field(await Listed(), "security.json", "Security:Elevation:DeveloperSecretKey");

        Assert.Equal(string.Empty, field.Value);
        Assert.Equal("generate", field.Action);
        Assert.True(field.Sensitive);
        Assert.False(field.Editable);
    }

    [Fact]
    public async Task Update_WritesTypedValuesAndKeepsTheRest()
    {
        var result = await SettingsEndpoints.Update(
            "backend.json",
            Update(("Backend:Comments:News", "false"), ("Backend:Downloads:MaxFileBytes", "200")),
            Catalog,
            TestLocales.Embedded,
            Security(),
            _logger,
            CancellationToken.None);

        Assert.IsType<NoContent>(result);
        var backend = Read("backend.json")["Backend"]!;
        Assert.False((bool?)backend["Comments"]!["News"]);
        Assert.Equal(200, (int?)backend["Downloads"]!["MaxFileBytes"]);
    }

    private void WriteFrontend(string locale) =>
        File.WriteAllText(
            PathOf("frontend.json"),
            $$"""{ "Frontend": { "Site": { "Title": "Behind", "DefaultLocale": "{{locale}}" } } }""");

    [Fact]
    public async Task Get_OffersTheAvailableLocalesByNameForTheDefaultLocale()
    {
        WriteFrontend("hu-HU");

        var response = await Listed();

        var field = Field(response, "frontend.json", SettingsLocaleExtensions.DefaultLocalePath);
        Assert.Contains(new SettingsOption("hu-HU", "Magyar"), field.Options!);
        Assert.Contains(new SettingsOption("en-US", "English (International)"), field.Options!);
        Assert.Null(Field(response, "frontend.json", "Frontend:Site:Title").Options);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("hu-HU")]
    public async Task Update_AcceptsAnAvailableDefaultLocale(string locale)
    {
        WriteFrontend("en-US");

        var result = await SettingsEndpoints.Update(
            "frontend.json",
            Update((SettingsLocaleExtensions.DefaultLocalePath, $"\"{locale}\"")),
            Catalog,
            TestLocales.Embedded,
            Security(),
            _logger,
            CancellationToken.None);

        Assert.IsType<NoContent>(result);
        Assert.Equal(locale, (string?)Read("frontend.json")["Frontend"]!["Site"]!["DefaultLocale"]);
    }

    [Theory]
    [InlineData("fr-FR")]
    [InlineData("../hu-HU")]
    [InlineData("")]
    public async Task Update_RejectsAnUnavailableDefaultLocale(string locale)
    {
        WriteFrontend("en-US");

        var result = await SettingsEndpoints.Update(
            "frontend.json",
            Update((SettingsLocaleExtensions.DefaultLocalePath, $"\"{locale}\"")),
            Catalog,
            TestLocales.Embedded,
            Security(),
            _logger,
            CancellationToken.None);

        Assert.IsType<BadRequest>(result);
        Assert.Equal("en-US", (string?)Read("frontend.json")["Frontend"]!["Site"]!["DefaultLocale"]);
    }

    [Fact]
    public async Task Update_ReplacesASensitiveValueThatHasNoAction()
    {
        File.WriteAllText(PathOf("database.json"), """{ "ConnectionStrings": { "Default": "Data Source=a.db" } }""");

        var result = await SettingsEndpoints.Update(
            "database.json",
            Update(("ConnectionStrings:Default", "\"Data Source=b.db\"")),
            Catalog,
            TestLocales.Embedded,
            Security(),
            _logger,
            CancellationToken.None);

        Assert.IsType<NoContent>(result);
        Assert.Equal("Data Source=b.db", (string?)Read("database.json")["ConnectionStrings"]!["Default"]);
    }

    [Theory]
    [InlineData("Security:Jwt:SigningKey", "\"typed\"")]
    [InlineData("Security:Jwt:Issuer", "5")]
    [InlineData("Security:Jwt:Missing", "\"x\"")]
    public async Task Update_RefusesInvalidChangesAndWritesNothing(string path, string json)
    {
        var before = File.ReadAllText(PathOf("security.json"));

        var result = await SettingsEndpoints.Update(
            "security.json",
            Update(("Security:Jwt:Audience", "\"changed\""), (path, json)),
            Catalog,
            TestLocales.Embedded,
            Security(),
            _logger,
            CancellationToken.None);

        Assert.IsType<BadRequest>(result);
        Assert.Equal(before, File.ReadAllText(PathOf("security.json")));
    }

    [Fact]
    public async Task Update_UnknownFile_IsNotFound()
    {
        var result = await SettingsEndpoints.Update(
            "../secret.json",
            Update(("A", "\"b\"")),
            Catalog,
            TestLocales.Embedded,
            Security(),
            _logger,
            CancellationToken.None);

        Assert.IsType<NotFound>(result);
    }

    [Fact]
    public async Task Update_ReadOnlyConfiguration_IsForbidden()
    {
        var before = File.ReadAllText(PathOf("backend.json"));

        var result = await SettingsEndpoints.Update(
            "backend.json",
            Update(("Backend:Comments:News", "false")),
            Catalog,
            TestLocales.Embedded,
            Security(readOnly: true),
            _logger,
            CancellationToken.None);

        var forbidden = Assert.IsType<JsonHttpResult<ConfigurationForbiddenResponse>>(result);
        Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
        Assert.Equal(ConfigurationForbiddenResponse.ConfigurationReadOnly, forbidden.Value);
        Assert.Equal(before, File.ReadAllText(PathOf("backend.json")));
    }

    [Fact]
    public async Task Generate_ReplacesTheJwtSigningKeyWithoutRevealingIt()
    {
        var result = await SettingsEndpoints.Generate(
            "security.json",
            new SettingsActionRequest("Security:Jwt:SigningKey"),
            Catalog,
            Security(),
            _logger,
            CancellationToken.None);

        var response = Assert.IsType<JsonHttpResult<SettingsActionResponse>>(result).Value!;
        var key = (string?)Read("security.json")["Security"]!["Jwt"]!["SigningKey"];
        Assert.Equal(64, key!.Length);
        Assert.NotEqual("hpFPS7Uz7BHTSWyZylBbjxnHlAU3FoIa", key);
        Assert.Null(response.OtpUri);
        Assert.DoesNotContain(key, JsonSerializer.Serialize(response));
        Assert.Equal("Behind Backend", (string?)Read("security.json")["Security"]!["Jwt"]!["Issuer"]);
    }

    [Fact]
    public async Task Generate_CreatesATotpSecretAndAnswersTheAuthenticatorUriOnce()
    {
        var result = await SettingsEndpoints.Generate(
            "security.json",
            new SettingsActionRequest("Security:SecretKey"),
            Catalog,
            Security(),
            _logger,
            CancellationToken.None);

        var response = Assert.IsType<JsonHttpResult<SettingsActionResponse>>(result).Value!;
        var value = (string?)Read("security.json")["Security"]!["SecretKey"];
        Assert.StartsWith("totp://", value);
        Assert.NotEqual("totp://YO7XF76XLQKJOMQ4FDAQXAESBI2CVOUL", value);
        Assert.Contains(value!["totp://".Length..].TrimEnd('='), response.OtpUri);
        Assert.StartsWith("otpauth://totp/", response.OtpUri);
    }

    [Fact]
    public async Task Generate_CreatesAMissingDeveloperSecretKey()
    {
        var result = await SettingsEndpoints.Generate(
            "security.json",
            new SettingsActionRequest("Security:Elevation:DeveloperSecretKey"),
            Catalog,
            Security(),
            _logger,
            CancellationToken.None);

        Assert.IsType<JsonHttpResult<SettingsActionResponse>>(result);
        var elevation = Read("security.json")["Security"]!["Elevation"]!;
        Assert.StartsWith("totp://", (string?)elevation["DeveloperSecretKey"]);
        Assert.True((bool?)elevation["Enabled"]);
    }

    [Fact]
    public async Task Generate_MissingSigningKeyCreatesItWithoutReplacingOtherSettings()
    {
        File.WriteAllText(PathOf("security.json"), """{ "Security": { "Jwt": { "Issuer": "x" } } }""");

        var result = await SettingsEndpoints.Generate(
            "security.json",
            new SettingsActionRequest("Security:Jwt:SigningKey"),
            Catalog,
            Security(),
            _logger,
            CancellationToken.None);

        Assert.IsType<JsonHttpResult<SettingsActionResponse>>(result);
        Assert.False(string.IsNullOrWhiteSpace((string?)Read("security.json")["Security"]!["Jwt"]!["SigningKey"]));
        Assert.Equal("x", (string?)Read("security.json")["Security"]!["Jwt"]!["Issuer"]);
    }

    [Theory]
    [InlineData("security.json", "Security:Jwt:Issuer")]
    [InlineData("security.json", "Security:MagicLink:ActualSecret")]
    [InlineData("backend.json", "Security:SecretKey")]
    public async Task Generate_RefusesWhatIsNotGeneratable(string file, string path)
    {
        var result = await SettingsEndpoints.Generate(
            file,
            new SettingsActionRequest(path),
            Catalog,
            Security(),
            _logger,
            CancellationToken.None);

        Assert.IsType<BadRequest>(result);
    }

    [Fact]
    public async Task Generate_UnknownFile_IsNotFound()
    {
        var result = await SettingsEndpoints.Generate(
            "unknown.json",
            new SettingsActionRequest("Security:SecretKey"),
            Catalog,
            Security(),
            _logger,
            CancellationToken.None);

        Assert.IsType<NotFound>(result);
    }

    [Fact]
    public async Task Generate_ReadOnlyConfiguration_IsForbidden()
    {
        var before = File.ReadAllText(PathOf("security.json"));

        var result = await SettingsEndpoints.Generate(
            "security.json",
            new SettingsActionRequest("Security:SecretKey"),
            Catalog,
            Security(readOnly: true),
            _logger,
            CancellationToken.None);

        Assert.Equal(
            StatusCodes.Status403Forbidden,
            Assert.IsType<JsonHttpResult<ConfigurationForbiddenResponse>>(result).StatusCode);
        Assert.Equal(before, File.ReadAllText(PathOf("security.json")));
    }

    [Fact]
    public async Task Rotate_ReplacesTheMagicLinkSecretAndKeepsTheOldOne()
    {
        Uuid.TryCreate("01a19375-e2a2-7b3e-a484-7cc04013c5f6", out var actual);
        var rotator = Rotator(out var store, Some(new MagicLinkSettings(actual, None)));

        var result = await SettingsEndpoints.Rotate(
            "security.json",
            new SettingsActionRequest("Security:MagicLink:ActualSecret"),
            Catalog,
            Security(),
            rotator,
            _logger,
            CancellationToken.None);

        var response = Assert.IsType<JsonHttpResult<SettingsActionResponse>>(result).Value!;
        var section = Read("security.json")["Security"]!["MagicLink"]!;
        Assert.Equal("Security:MagicLink:ActualSecret", response.Path);
        Assert.Null(response.OtpUri);
        Assert.Equal("uuid://01a19375-e2a2-7b3e-a484-7cc04013c5f6", (string?)section["OldSecret"]);
        Assert.NotEqual("uuid://01a19375-e2a2-7b3e-a484-7cc04013c5f6", (string?)section["ActualSecret"]);
        Assert.Equal(
            Some(Now),
            store.Current.Bind(settings => settings.ActualSecret.CreatedAt));
    }

    [Fact]
    public async Task Rotate_InitializesMissingMagicLinksAndPreservesConfiguredLimits()
    {
        File.WriteAllText(PathOf("security.json"), """{"Security":{"MagicLink":{"RequestLimit":19}}}""");
        var rotator = Rotator(out var store);
        var result = await SettingsEndpoints.Rotate("security.json",
            new SettingsActionRequest("Security:MagicLink:ActualSecret"), Catalog, Security(), rotator,
            _logger, CancellationToken.None);
        Assert.IsType<JsonHttpResult<SettingsActionResponse>>(result);
        var initialized = Assert.Single(store.Current.AsEnumerable());
        Assert.Equal(Some(Now), initialized.ActualSecret.CreatedAt);
        Assert.Equal(Some(19), initialized.RequestLimit);
        Assert.Equal(initialized.ActualSecret.ToConfigurationValue(),
            (string?)Read("security.json")["Security"]!["MagicLink"]!["ActualSecret"]);
        Assert.Equal(19, (int?)Read("security.json")["Security"]!["MagicLink"]!["RequestLimit"]);
    }

    [Fact]
    public async Task Rotate_WithoutMagicLinks_IsNotFound()
    {
        var result = await SettingsEndpoints.Rotate(
            "security.json",
            new SettingsActionRequest("Security:MagicLink:ActualSecret"),
            Catalog,
            Security(),
            Rotator(out _),
            _logger,
            CancellationToken.None);

        Assert.IsType<NotFound>(result);
    }

    [Theory]
    [InlineData("security.json", "Security:Jwt:SigningKey")]
    [InlineData("security.json", "Security:Jwt:Issuer")]
    [InlineData("backend.json", "Security:MagicLink:ActualSecret")]
    public async Task Rotate_RefusesWhatIsNotRotatable(string file, string path)
    {
        var result = await SettingsEndpoints.Rotate(
            file,
            new SettingsActionRequest(path),
            Catalog,
            Security(),
            Rotator(out _),
            _logger,
            CancellationToken.None);

        Assert.IsType<BadRequest>(result);
    }

    [Fact]
    public async Task Rotate_ReadOnlyConfiguration_IsForbidden()
    {
        var result = await SettingsEndpoints.Rotate(
            "security.json",
            new SettingsActionRequest("Security:MagicLink:ActualSecret"),
            Catalog,
            Security(readOnly: true),
            Rotator(out _),
            _logger,
            CancellationToken.None);

        Assert.Equal(
            StatusCodes.Status403Forbidden,
            Assert.IsType<JsonHttpResult<ConfigurationForbiddenResponse>>(result).StatusCode);
    }
}
