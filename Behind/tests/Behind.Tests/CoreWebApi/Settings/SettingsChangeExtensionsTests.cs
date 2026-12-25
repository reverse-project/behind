using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Behind.Common.Configuration;
using Behind.Common.Modules;
using Behind.Core.Common.Configuration;
using Behind.Core.WebApi.Settings;
using Behind.Forum.WebApi;
using Behind.MarkdownViewer.WebApi;

namespace Behind.Tests.CoreWebApi.Settings;

public sealed class SettingsChangeExtensionsTests
{
    private const string Security = "security.json";

    private static readonly JsonObject Root = JsonNode.Parse(
        """
        {
          "Security": {
            "SecretKey": "totp://ABCDEFGH",
            "Jwt": { "Issuer": "me", "SigningKey": "signing-key-value" },
            "Elevation": { "Enabled": true },
            "MagicLink": { "ActualSecret": "uuid://x", "RequestLimit": 5 }
          },
          "ConnectionStrings": { "Default": "Data Source=a.db" }
        }
        """)!.AsObject();

    private static IReadOnlyDictionary<string, JsonElement> Values(params (string Path, string Json)[] pairs) =>
        pairs.ToDictionary(pair => pair.Path, pair => JsonDocument.Parse(pair.Json).RootElement.Clone());

    private static IReadOnlyDictionary<string, JsonNode?> Planned(string file, params (string Path, string Json)[] pairs) =>
        Root.PlanChanges(file, Values(pairs)).Match(
            () => throw new InvalidOperationException("The change was refused."),
            planned => planned);

    [Fact]
    public void McpDefaultsAreExposedAndEditableWhenMissing()
    {
        var root = JsonNode.Parse("""{"Backend":{}}""")!.AsObject();
        var fields = KnownSettings.Fields(root, "backend.json", []);
        Assert.False(fields.Single(field => field.Path == "Backend:Accounts:ServiceUser").Value.GetValue<bool>());
        Assert.False(fields.Single(field => field.Path == "Backend:Mcp:Enabled").Value.GetValue<bool>());
        Assert.Equal(new McpConfiguration().MaxRequestBytes, fields.Single(field => field.Path == "Backend:Mcp:MaxRequestBytes").Value.GetValue<int>());
        Assert.Empty(fields.Single(field => field.Path == "Backend:Mcp:AllowedOrigins").Value.AsArray());
        Assert.NotEqual(None, root.PlanChanges("backend.json", Values(("Backend:Accounts:ServiceUser", "true"),
            ("Backend:Mcp:MaxRequestBytes", "10"), ("Backend:Mcp:AllowedOrigins", """["https://example.com"]"""))));
        Assert.Equal(None, root.PlanChanges("backend.json", Values(("Backend:Mcp:MaxRequestBytes", "0"))));
        Assert.Equal(None, root.PlanChanges("backend.json", Values(("Backend:Mcp:MaxResponseBytes", "1.5"))));
        Assert.Equal(None, root.PlanChanges("backend.json", Values(("Backend:Mcp:AllowedOrigins", """["https://example.com/"]"""))));
        Assert.Equal(None, root.PlanChanges("backend.json", Values(("Backend:Mcp:AllowedOrigins", """["*",42]"""))));
        Assert.Equal(None, JsonNode.Parse("""{"Backend":{"Mcp":"invalid"}}""")!.AsObject()
            .PlanChanges("backend.json", Values(("Backend:Mcp:Enabled", "true"))));
    }

    [Theory]
    [InlineData("\"https://example.com\"", false)]
    [InlineData("""["https://example.com","http://localhost:3000"]""", true)]
    [InlineData("""["ftp://example.com"]""", false)]
    [InlineData("""["https://user@example.com"]""", false)]
    [InlineData("""["https://example.com?x=1"]""", false)]
    [InlineData("""[" https://example.com"]""", false)]
    [InlineData("""[42]""", false)]
    public void McpAllowedOriginsRequireAbsoluteHttpOriginsWithoutAdditionalComponents(string value, bool expected)
    {
        var element = JsonDocument.Parse(value).RootElement;
        Assert.Equal(expected, McpSettings.IsValid("backend.json", "Backend:Mcp:AllowedOrigins", element));
    }

    [Fact]
    public void PlanChanges_AcceptsValuesOfTheSameType()
    {
        var planned = Planned(Security, ("Security:Jwt:Issuer", "\"you\""), ("Security:Elevation:Enabled", "false"), ("Security:MagicLink:RequestLimit", "9"));

        Assert.Equal("you", (string?)planned["Security:Jwt:Issuer"]);
        Assert.False((bool?)planned["Security:Elevation:Enabled"]);
        Assert.Equal(9, (int?)planned["Security:MagicLink:RequestLimit"]);
    }

    [Fact]
    public void PlanChanges_AcceptsANewSensitiveValue()
    {
        var planned = Planned(Security, ("ConnectionStrings:Default", "\"Data Source=b.db\""));

        Assert.Equal("Data Source=b.db", (string?)planned["ConnectionStrings:Default"]);
    }

    [Theory]
    [InlineData("Security:Jwt:Issuer", "true")]
    [InlineData("Security:Jwt:Issuer", "5")]
    [InlineData("Security:Elevation:Enabled", "\"false\"")]
    [InlineData("Security:MagicLink:RequestLimit", "\"9\"")]
    [InlineData("Security:Jwt:Missing", "\"x\"")]
    [InlineData("Security:Jwt", "\"x\"")]
    [InlineData("ConnectionStrings:Default", "\"\"")]
    [InlineData("ConnectionStrings:Default", "\"  \"")]
    public void PlanChanges_RefusesWhatDoesNotFitTheExistingValue(string path, string json)
    {
        Assert.Equal(None, Root.PlanChanges(Security, Values((path, json))));
    }

    [Theory]
    [InlineData("Security:SecretKey")]
    [InlineData("Security:Jwt:SigningKey")]
    [InlineData("Security:MagicLink:ActualSecret")]
    public void PlanChanges_RefusesValuesThatHaveAGenerateOrRotateAction(string path)
    {
        Assert.Equal(None, Root.PlanChanges(Security, Values((path, "\"typed\""))));
    }

    [Fact]
    public void PlanChanges_ActionPathsAreEditableInOtherFiles()
    {
        var planned = Planned("other.json", ("Security:SecretKey", "\"typed\""));

        Assert.Equal("typed", (string?)planned["Security:SecretKey"]);
    }

    [Fact]
    public void PlanChanges_RefusesEverythingWhenOneChangeIsInvalid()
    {
        Assert.Equal(None, Root.PlanChanges(Security, Values(("Security:Jwt:Issuer", "\"you\""), ("Missing", "\"x\""))));
    }

    [Fact]
    public void PlanChanges_WithoutChanges_IsEmpty()
    {
        Assert.Empty(Planned(Security));
    }

    [Fact]
    public void PlanChanges_AcceptsBlankNonSensitiveValuesAndRejectsDuplicatePathsIgnoringCase()
    {
        Assert.Equal(string.Empty, (string?)Planned(Security, ("Security:Jwt:Issuer", "\"\""))["Security:Jwt:Issuer"]);
        Assert.Equal(None, Root.PlanChanges(Security, Values(
            ("Security:Jwt:Issuer", "\"first\""),
            ("security:jwt:issuer", "\"second\""))));
    }

    [Theory]
    [InlineData("Password")]
    [InlineData("MagicLink")]
    [InlineData("Oidc")]
    [InlineData("TwoFactor")]
    [InlineData("Passkey")]
    [InlineData("EmailTwoFactor")]
    [InlineData("SubaccountSwitch")]
    public void MissingAccountModesCanBeDisplayedAndSaved(string mode)
    {
        var root = JsonNode.Parse("""{"Backend":{"Accounts":{"SignIn":true}}}""")!.AsObject();
        var path = $"Backend:Accounts:{mode}";
        var field = Assert.Single(AccountModeSettings.Missing(root, "backend.json"), field => field.Path == path);

        Assert.Equal("boolean", field.Type);
        Assert.Equal("true", field.Value);
        Assert.True(field.Editable);
        var changes = root.PlanChanges("backend.json", Values((path, "false")));
        Assert.False((bool?)changes.Match(() => throw new InvalidOperationException(), found => found[path]));
        Assert.Equal(None, root.PlanChanges("backend.json", Values((path, "\"false\""))));
        Assert.Equal(None, root.PlanChanges("other.json", Values((path, "false"))));
    }

    [Fact]
    public void MissingAccountModesDoNotReplaceAnIncompatibleSection()
    {
        var root = JsonNode.Parse("""{"Backend":{"Accounts":"invalid"}}""")!.AsObject();

        Assert.Empty(AccountModeSettings.Missing(root, "backend.json"));
        Assert.Equal(None, root.PlanChanges("backend.json", Values(("Backend:Accounts:Password", "false"))));
    }

    [Fact]
    public void AccountModeSettingsOnlyAddsAbsentBackendModesAndRecognizesBooleanPasswordSwitches()
    {
        var root = JsonNode.Parse("""{"Backend":{"Accounts":{"Password":true}}}""")!.AsObject();
        const string passwordPath = "Backend:Accounts:Password";
        const string magicLinkPath = "Backend:Accounts:MagicLink";

        Assert.False(AccountModeSettings.CanAdd(root, "other.json", magicLinkPath));
        Assert.False(AccountModeSettings.CanAdd(root, "backend.json", "Backend:Accounts:Unknown"));
        Assert.False(AccountModeSettings.CanAdd(root, "backend.json", passwordPath));
        Assert.True(AccountModeSettings.CanAdd(root, "BACKEND.JSON", magicLinkPath));
        Assert.False(AccountModeSettings.CanAdd(
            JsonNode.Parse("""{"Backend":"invalid"}""")!.AsObject(), "backend.json", magicLinkPath));
        Assert.False(AccountModeSettings.CanAdd(
            JsonNode.Parse("""{"Backend":{"Accounts":"invalid"}}""")!.AsObject(), "backend.json", magicLinkPath));

        Assert.True(AccountModeSettings.IsPasswordSwitch("BACKEND.JSON", passwordPath, JsonValue.Create(false)!));
        Assert.False(AccountModeSettings.IsPasswordSwitch("other.json", passwordPath, JsonValue.Create(true)!));
        Assert.False(AccountModeSettings.IsPasswordSwitch("backend.json", magicLinkPath, JsonValue.Create(true)!));
        Assert.False(AccountModeSettings.IsPasswordSwitch("backend.json", passwordPath, JsonValue.Create("true")!));
    }

    [Fact]
    public void MissingKnownValuesAreTypedAndUnknownOrConflictingPathsAreRejected()
    {
        var root = JsonNode.Parse("""{"Backend":{"Scheduler":{},"Accounts":"invalid"}}""")!.AsObject();
        var fields = KnownSettings.Fields(root, "backend.json", []);
        Assert.Equal(SchedulerConfiguration.DefaultTickSeconds,
            fields.Single(field => field.Path == "Backend:Scheduler:TickSeconds").Value.GetValue<int>());
        Assert.DoesNotContain(fields, field => field.Path.StartsWith("Backend:Accounts:"));
        Assert.NotEqual(None, root.PlanChanges("backend.json", Values(("Backend:Scheduler:TickSeconds", "30"))));
        Assert.Equal(None, root.PlanChanges("backend.json", Values(("Backend:Scheduler:TickSeconds", "\"30\""))));
        Assert.Equal(None, root.PlanChanges("backend.json", Values(("Backend:Scheduler:Unknown", "30"))));
        Assert.Equal(None, root.PlanChanges("backend.json", Values(("Backend:Accounts:SignIn", "false"))));
        Assert.Equal(None, root.PlanChanges("backend.json", Values(("Backend:Scheduler", "{}"))));
    }

    [Fact]
    public void ModuleSwitchesOnlyAcceptInstalledKeys()
    {
        var root = JsonNode.Parse("""{"Backend":{"Modules":{"forum":false,"uninstalled":true}}}""")!.AsObject();
        var fields = KnownSettings.Fields(root, "backend.json", ["forum", "sport"]);
        Assert.False(fields.Single(field => field.Path == "Backend:Modules:forum").Value.GetValue<bool>());
        Assert.True(fields.Single(field => field.Path == "Backend:Modules:sport").Value.GetValue<bool>());
        Assert.NotEqual(None, root.PlanChanges("backend.json", Values(("Backend:Modules:sport", "false")), ["forum", "sport"]));
        Assert.Equal(None, root.PlanChanges("backend.json", Values(("Backend:Modules", """{"forum":true}""")), ["forum"]));
        Assert.Equal(None, root.PlanChanges("backend.json", Values(("Backend:Modules:uninstalled", "false")), ["forum"]));
        Assert.Equal(None, root.PlanChanges("backend.json", Values(("Backend:Modules:core", "false")), ["forum"]));
        Assert.Equal(None, root.PlanChanges("backend.json", Values(("Backend:Modules:forum", "\"false\"")), ["forum"]));
    }

    [Fact]
    public void StructuredValuesPreserveMaskedConnectionsAndRejectOverlappingChanges()
    {
        var root = JsonNode.Parse("""{"ConnectionStrings":{"Default":"a-secret-value","Old":"to-remove"}}""")!.AsObject();
        var values = Values(("ConnectionStrings", """{"Default":"a-..........ue","New":"new-secret"}"""));
        var planned = root.PlanChanges("database.json", values).Match(
            () => throw new InvalidOperationException(), found => found);
        Assert.Equal("a-secret-value", (string?)planned["ConnectionStrings"]!["Default"]);
        Assert.Null(planned["ConnectionStrings"]!["Old"]);
        Assert.Equal("new-secret", (string?)planned["ConnectionStrings"]!["New"]);
        Assert.Equal(None, root.PlanChanges("database.json", Values(
            ("ConnectionStrings", "{}"), ("ConnectionStrings:Default", "\"new\""))));
        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings", """{"Bad":1}"""))));
    }

    [Fact]
    public void ExistingArrayEntriesRemainEditableAndStoredCasingIsPreserved()
    {
        var root = JsonNode.Parse("""{"custom":{"items":[{"name":"old"}]}}""")!.AsObject();
        var planned = root.PlanChanges("other.json", Values(("Custom:Items:0:Name", "\"new\"")))
            .GetOrElse(new Dictionary<string, JsonNode?>());
        Assert.Equal("new", (string?)planned["custom:items:0:name"]);
    }

    [Fact]
    public void ConnectionMapsPreserveBlankSecretsAllowExplicitClearingAndRejectDuplicateNames()
    {
        var root = JsonNode.Parse("""{"ConnectionStrings":{"Default":"secret","Empty":""}}""")!.AsObject();
        var planned = root.PlanChanges("database.json", Values(("ConnectionStrings",
            """{"Default":"","Empty":"","New":"new-secret"}"""))).GetOrElse(new Dictionary<string, JsonNode?>());
        Assert.Equal("secret", (string?)planned["ConnectionStrings"]!["Default"]);
        Assert.Equal("", (string?)planned["ConnectionStrings"]!["Empty"]);
        Assert.Equal("new-secret", (string?)planned["ConnectionStrings"]!["New"]);
        Assert.NotEqual(None, root.PlanChanges("database.json", Values(("ConnectionStrings", """{"Default":null}"""))));
        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings",
            """{"Default":"x","default":"y"}"""))));
        Assert.Equal(None, root.PlanChanges("database.json", Values(
            ("ConnectionStrings:Default", "\"x\""), ("connectionstrings:default", "\"y\""))));
    }

    [Fact]
    public void ConnectionMapRenamesPreserveUniqueMaskedValuesAndRejectAmbiguousMasks()
    {
        var root = JsonNode.Parse(
            """{"ConnectionStrings":{"Default":"a-secret-value","One":"cd1234xy","Two":"ef5678xy"}}""")!.AsObject();
        var renamed = root.PlanChanges("database.json", Values(("ConnectionStrings",
            """{"Renamed":"a-..........ue","one":"cd....xy","Two":"ef....xy"}""")))
            .GetOrElse(new Dictionary<string, JsonNode?>());

        Assert.Equal("a-secret-value", (string?)renamed["ConnectionStrings"]!["Renamed"]);
        Assert.Equal("cd1234xy", (string?)renamed["ConnectionStrings"]!["one"]);
        Assert.Equal("ef5678xy", (string?)renamed["ConnectionStrings"]!["Two"]);
        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings", """{"Renamed":"ab....xy"}"""))));
        Assert.NotEqual(None, root.PlanChanges("database.json", Values(("ConnectionStrings", """{"New":"new-secret"}"""))));
    }

    [Fact]
    public void ConnectionMapRejectsAStaleMaskedValueButAcceptsANewSecret()
    {
        var root = JsonNode.Parse(
            """{"ConnectionStrings":{"Default":"a-current-secret"}}""")!.AsObject();
        Assert.Equal(None, root.PlanChanges("database.json", Values(
            ("ConnectionStrings", """{"Default":"a...............et"}"""))));
        var planned = root.PlanChanges("database.json", Values(
            ("ConnectionStrings", """{"Default":"a-new-secret"}"""))).Match(
                () => throw new InvalidOperationException(), found => found);
        Assert.Equal("a-new-secret", (string?)planned["ConnectionStrings"]!["Default"]);
    }

    [Fact]
    public void MissingDefaultsRespectPropertyCasingAndModuleDescriptors()
    {
        var root = JsonNode.Parse("""{"backend":{"accounts":{},"scheduler":{}}}""")!.AsObject();
        var fields = KnownSettings.Fields(root, "backend.json", []);
        Assert.True(fields.Single(field => field.Path == "backend:accounts:SignIn").Value.GetValue<bool>());
        Assert.Equal(SchedulerConfiguration.DefaultTickSeconds,
            fields.Single(field => field.Path == "backend:scheduler:TickSeconds").Value.GetValue<int>());
        Assert.Empty(KnownSettings.Fields(new JsonObject(), "forum.json", []));
        Assert.Empty(KnownSettings.Fields(new JsonObject(), "markdownviewer.json", []));
        Assert.Equal("Post", KnownSettings.Fields(new JsonObject(), "forum.json", [], ForumModule.Descriptor.ConfigurationFields)
            .Single(field => field.Path == "Forum:Moderation").Value.GetValue<string>());
        Assert.Equal("README.md", KnownSettings.Fields(new JsonObject(), "markdownviewer.json", [], MarkdownViewerModule.Descriptor.ConfigurationFields)
            .Single(field => field.Path == "MarkdownViewer:DefaultDocument").Value.GetValue<string>());
    }

    [Fact]
    public void ModuleFieldsPreserveCasingAndRejectWrongFilesTypesAndConflictingSections()
    {
        var fields = ForumModule.Descriptor.ConfigurationFields;
        var root = JsonNode.Parse("""{"forum":{"allowBoardOverrides":true}}""")!.AsObject();
        var listed = KnownSettings.Fields(root, "FORUM.JSON", [], fields);
        Assert.True(listed.Single(field => field.Path == "forum:allowBoardOverrides").Value.GetValue<bool>());
        Assert.NotEqual(None, root.PlanChanges("forum.json", Values(("Forum:AllowBoardOverrides", "false")), [], fields));
        Assert.Equal(None, root.PlanChanges("forum.json", Values(("Forum:AllowBoardOverrides", "\"false\"")), [], fields));
        Assert.Equal(None, new JsonObject().PlanChanges("other.json", Values(("Forum:Moderation", "\"Pre\"")), [], fields));
        Assert.NotEqual(None, root.PlanChanges("forum.json", Values(("Forum:Moderation", "\"Pre\"")), [], fields));
        Assert.Equal(None, root.PlanChanges("forum.json", Values(("Forum:Moderation", "\"invalid\"")), [], fields));
        Assert.Equal(None, root.PlanChanges("forum.json", Values(("Forum:Moderation", "\"2\"")), [], fields));
        var invalid = JsonNode.Parse("""{"Forum":"invalid"}""")!.AsObject();
        Assert.Empty(KnownSettings.Fields(invalid, "forum.json", [], fields));
        Assert.Equal(None, invalid.PlanChanges("forum.json", Values(("Forum:Moderation", "\"Pre\"")), [], fields));
    }

    [Fact]
    public void ModuleFieldsDoNotRequireAConfigurationSchemaSection()
    {
        var field = new ModuleConfigurationField("example.json", "Custom:Limit",
            JsonSerializer.SerializeToElement(42),
            value => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) && number > 0);
        var root = new JsonObject();
        Assert.Equal(42, KnownSettings.Fields(root, "example.json", [], [field]).Single().Value.GetValue<int>());
        Assert.NotEqual(None, root.PlanChanges("example.json", Values(("Custom:Limit", "5")), [], [field]));
        Assert.Equal(None, root.PlanChanges("example.json", Values(("Custom:Limit", "0")), [], [field]));
        Assert.Equal(None, root.PlanChanges("example.json", Values(("Custom:Limit", "5"))));
    }

    [Fact]
    public void MissingStringListAcceptsArrayButNotOtherTypes()
    {
        var root = new JsonObject();
        var fields = KnownSettings.Fields(root, "frontend.json", []);
        Assert.IsType<JsonArray>(fields.Single(field => field.Path == "Frontend:StaticFiles:CompressedMimeTypes").Value);
        Assert.NotEqual(None, root.PlanChanges("frontend.json", Values(("Frontend:StaticFiles:CompressedMimeTypes", """["text/plain"]"""))));
        Assert.Equal(None, root.PlanChanges("frontend.json", Values(("Frontend:StaticFiles:CompressedMimeTypes", "\"text/plain\""))));
    }

    [Theory]
    [InlineData("""{"":"secret"}""")]
    [InlineData("""{"bad:name":"secret"}""")]
    [InlineData("""{"Default":true}""")]
    [InlineData("""{"Default":[] }""")]
    [InlineData("""{"Default":{} }""")]
    [InlineData("""{"Default":"x","default":"y"}""")]
    public void SensitiveMapRejectsInvalidKeysAndValues(string json)
    {
        var root = JsonNode.Parse("""{"ConnectionStrings":{"Default":"existing"}}""")!.AsObject();
        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings", json))));
    }

    [Fact]
    public void SensitiveMapsPreserveSamePositionAndRejectAmbiguousOrUnknownMasks()
    {
        var root = JsonNode.Parse("""{"ConnectionStrings":{"First":"ab1234yz","Second":"ab5678yz"}}""")!.AsObject();
        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings", """{"First":"ab....yz"}"""))));
        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings", """{"Renamed":"ab....yz"}"""))));
        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings", """{"Renamed":"zz....zz"}"""))));
        var result = root.PlanChanges("database.json", Values(("ConnectionStrings", """{"First":" ","Second":null,"New":""}""")))
            .Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal("ab1234yz", (string?)result["ConnectionStrings"]!["First"]);
        Assert.Null(result["ConnectionStrings"]!["Second"]);
        Assert.Equal("", (string?)result["ConnectionStrings"]!["New"]);
    }

    [Fact]
    public void KnownPathsTraverseArraysCaseInsensitivelyAndStopAtMalformedNodes()
    {
        var root = JsonNode.Parse("""{"Mixed":{"Items":[{"Name":"value"},null]}}""")!.AsObject();
        Assert.Equal("value", KnownSettings.FindNode(root, "mixed:items:0:name").Match(
            () => throw new InvalidOperationException(), node => node.GetValue<string>()));
        Assert.Equal("Mixed:Items:0:Name", KnownSettings.ActualPath(root, "mixed:items:0:name"));
        Assert.Equal("Mixed:Items:9:Name", KnownSettings.ActualPath(root, "mixed:items:9:Name"));
        Assert.Equal(None, KnownSettings.FindNode(root, "mixed:items:-1:name"));
        Assert.Equal(None, KnownSettings.FindNode(root, "mixed:items:1:name"));
        Assert.Equal(None, KnownSettings.FindNode(root, "mixed:items:0:name:child"));
    }

    [Theory]
    [InlineData("Items:2")]
    [InlineData("Items:-1")]
    [InlineData("Items:not-an-index")]
    [InlineData("Items:1")]
    [InlineData("Items:0:child")]
    public void KnownPathsRejectInvalidArrayTraversal(string path)
    {
        var root = JsonNode.Parse("""{"Items":["value",null]}""")!.AsObject();
        Assert.Equal(None, KnownSettings.FindNode(root, path));
    }

    [Fact]
    public void KnownFieldsUseDefaultsForNullValuesAndOmitMalformedValues()
    {
        var root = JsonNode.Parse("""{"backend":{"scheduler":{"TickSeconds":null},"accounts":42,"modules":{"forum":null,"sport":[]}}}""")!.AsObject();
        var fields = KnownSettings.Fields(root, "BACKEND.JSON", ["forum", "sport"]);

        Assert.Equal(SchedulerConfiguration.DefaultTickSeconds,
            fields.Single(field => field.Path == "backend:scheduler:TickSeconds").Value.GetValue<int>());
        Assert.True(fields.Single(field => field.Path == "backend:modules:forum").Value.GetValue<bool>());
        Assert.DoesNotContain(fields, field => field.Path.StartsWith("backend:accounts:", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(fields, field => field.Path.Equals("backend:modules:sport", StringComparison.OrdinalIgnoreCase));
        Assert.NotEqual(None, root.PlanChanges("backend.json", Values(("backend:scheduler:TickSeconds", "12"))));
        Assert.Equal(None, root.PlanChanges("backend.json", Values(("backend:scheduler:TickSeconds", "null"))));
    }

    [Fact]
    public void ModuleFieldsUseNullDefaultsRejectMalformedValuesAndLeaveRootUnchanged()
    {
        var field = new ModuleConfigurationField("example.json", "Custom:Items",
            JsonSerializer.SerializeToElement(new[] { "default" }),
            value => value.ValueKind == JsonValueKind.Array);
        var root = JsonNode.Parse("""{"custom":{"items":null}}""")!.AsObject();
        var original = root.ToJsonString();
        var listed = KnownSettings.Fields(root, "example.json", [], [field]);
        Assert.Equal("""["default"]""", listed.Single().Value.ToJsonString());

        var planned = root.PlanChanges("example.json", Values(("CUSTOM:ITEMS", """["new"]""")), [], [field])
            .Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal("""["new"]""", planned["custom:items"]!.ToJsonString());
        Assert.Equal(original, root.ToJsonString());
        Assert.Equal(None, root.PlanChanges("example.json", Values(("Custom:Items", "null")), [], [field]));
        Assert.Equal(None, root.PlanChanges("example.json", Values(("Custom:Items:0", "\"new\"")), [], [field]));
        Assert.Empty(KnownSettings.Fields(JsonNode.Parse("""{"Custom":{"Items":false}}""")!.AsObject(), "example.json", [], [field]));
    }

    [Theory]
    [InlineData("Serilog:MinimumLevel", true)]
    [InlineData("serilog:minimumlevel:override", true)]
    [InlineData("OpenTelemetry", true)]
    [InlineData("opentelemetry:traces", true)]
    [InlineData("OpenTelemetryOther", false)]
    [InlineData("Serilog:WriteTo", false)]
    public void KnownManagedAppSettingsPathsRespectBoundaries(string path, bool expected) =>
        Assert.Equal(expected, KnownSettings.IsManagedAppSettingsPath(path));

    [Fact]
    public void KnownModuleSwitchesSkipInvalidNamesAndMalformedValues()
    {
        var root = JsonNode.Parse("""{"backend":{"modules":{"good":false,"bad":"true"}}}""")!.AsObject();
        var fields = KnownSettings.Fields(root, "BACKEND.JSON", ["good", "bad", "", "a:b", "new"]);
        Assert.False(fields.Single(field => field.Path == "backend:modules:good").Value.GetValue<bool>());
        Assert.True(fields.Single(field => field.Path == "backend:modules:new").Value.GetValue<bool>());
        Assert.DoesNotContain(fields, field => field.Path == "backend:modules:bad" || field.Path == "backend:modules:a:b");
        Assert.DoesNotContain(KnownSettings.Fields(JsonNode.Parse("""{"Backend":{"Modules":3}}""")!.AsObject(), "backend.json", ["new"]),
            field => field.Path.StartsWith("Backend:Modules:", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void MissingAccountModesHandleMissingNullAndExistingParents()
    {
        const string path = "Backend:Accounts:Password";
        Assert.True(AccountModeSettings.CanAdd(new JsonObject(), "backend.json", path));
        Assert.True(AccountModeSettings.CanAdd(JsonNode.Parse("""{"Backend":{"Accounts":{"Password":null}}}""")!.AsObject(), "backend.json", path));
        Assert.False(AccountModeSettings.CanAdd(new JsonObject(), "backend.json", "backend:accounts:password"));
        Assert.Empty(AccountModeSettings.Missing(new JsonObject(), "other.json"));
        Assert.True(AccountModeSettings.IsPasswordSwitch("backend.json", path, JsonValue.Create(true)!));
    }

    [Theory]
    [InlineData("Serilog:MinimumLevel:Default")]
    [InlineData("OpenTelemetry:IsEnabled")]
    public void GenericChangesCannotEditManagedAppSettings(string path)
    {
        var root = JsonNode.Parse("""{"Serilog":{"MinimumLevel":{"Default":"Information"}},"OpenTelemetry":{"IsEnabled":true}}""")!.AsObject();
        var value = path.StartsWith("Serilog") ? "\"Debug\"" : "false";
        Assert.Equal(None, root.PlanChanges("appsettings.json", Values((path, value))));
        Assert.NotEqual(None, root.PlanChanges("other.json", Values((path, value))));
    }

    [Fact]
    public void SensitiveMapRejectsAmbiguousRepeatedSecretDuringRename()
    {
        var root = JsonNode.Parse("""{"ConnectionStrings":{"First":"same-secret","Second":"same-secret"}}""")!.AsObject();
        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings", """{"Renamed":"sa.......et"}"""))));
        var kept = root.PlanChanges("database.json", Values(("ConnectionStrings", """{"First":"sa.......et"}""")))
            .Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal("same-secret", (string?)kept["ConnectionStrings"]!["First"]);
    }

    [Fact]
    public void ModuleFieldsPreserveAndCoerceArrayAndObjectValues()
    {
        var fields = new[]
        {
            new ModuleConfigurationField("example.json", "Custom:Items",
                JsonSerializer.SerializeToElement(new[] { "default" }),
                value => value.ValueKind == JsonValueKind.Array),
            new ModuleConfigurationField("example.json", "Custom:Options",
                JsonSerializer.SerializeToElement(new { Enabled = false }),
                value => value.ValueKind == JsonValueKind.Object)
        };
        var root = JsonNode.Parse("""{"Custom":{"Items":["old"],"Options":{"Enabled":false}}}""")!.AsObject();

        var listed = KnownSettings.Fields(root, "example.json", [], fields);
        Assert.IsType<JsonArray>(listed.Single(field => field.Path == "Custom:Items").Value);
        Assert.IsType<JsonObject>(listed.Single(field => field.Path == "Custom:Options").Value);

        var planned = root.PlanChanges("example.json", Values(
                ("Custom:Items", """["new","item"]"""),
                ("Custom:Options", """{"Enabled":true}""")), [], fields)
            .Match(() => throw new InvalidOperationException("The changes were refused."), value => value);

        Assert.Equal("""["new","item"]""", planned["Custom:Items"]!.ToJsonString());
        Assert.Equal("""{"Enabled":true}""", planned["Custom:Options"]!.ToJsonString());
    }

    [Fact]
    public void KnownSettingsPrivateKindAndResolveHandleOptionalTypesAndReferences()
    {
        var kind = typeof(KnownSettings).GetMethod("Kind", BindingFlags.NonPublic | BindingFlags.Static)!;

        Assert.Equal(Some("boolean"), (Option<string>)kind.Invoke(null,
            [JsonNode.Parse("""{"type":["null","boolean"]}""")])!);
        Assert.Equal(Some("string"), (Option<string>)kind.Invoke(null,
            [JsonNode.Parse("""{"type":"string"}""")])!);
        Assert.Equal(None, (Option<string>)kind.Invoke(null, [JsonNode.Parse("""{"type":["null"]}""")])!);
        Assert.Equal(None, (Option<string>)kind.Invoke(null, [new JsonObject()])!);

        var schema = (JsonObject)typeof(KnownSettings)
            .GetField("Schema", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        var referenced = FindReference(schema);
        Assert.NotNull(referenced);

        var resolve = typeof(KnownSettings).GetMethod("Resolve", BindingFlags.NonPublic | BindingFlags.Static)!;
        var resolved = Assert.IsType<JsonObject>(resolve.Invoke(null, [referenced]));
        Assert.NotNull(resolved["properties"] ?? resolved["type"]);
        var direct = JsonNode.Parse("""{"type":"string"}""")!.AsObject();
        Assert.Same(direct, resolve.Invoke(null, [direct]));

        static JsonObject? FindReference(JsonNode? node)
        {
            if (node is JsonObject obj)
            {
                if (obj["$ref"] is not null)
                {
                    return obj;
                }

                return obj.Select(pair => FindReference(pair.Value)).FirstOrDefault(found => found is not null);
            }

            return node is JsonArray array
                ? array.Select(FindReference).FirstOrDefault(found => found is not null)
                : null;
        }
    }

    [Fact]
    public void KnownSettingsPrivateDefaultUsesDirectOwnerAndDeclaredDefaults()
    {
        var method = typeof(KnownSettings).GetMethod("Default", BindingFlags.NonPublic | BindingFlags.Static)!;

        var direct = Assert.IsAssignableFrom<JsonNode>(method.Invoke(null, ["AllowedHosts", new JsonObject(), "string"]));
        Assert.Equal("\"*\"", direct.ToJsonString());

        var reflected = Assert.IsAssignableFrom<JsonNode>(method.Invoke(null,
            ["Backend:Scheduler:TickSeconds", new JsonObject(), "integer"]));
        Assert.Equal(SchedulerConfiguration.DefaultTickSeconds, reflected.GetValue<int>());

        var declared = Assert.IsAssignableFrom<JsonNode>(method.Invoke(null,
            ["Unknown:Value", JsonNode.Parse("""{"default":"schema-value"}""")!.AsObject(), "string"]));
        Assert.Equal("\"schema-value\"", declared.ToJsonString());

        var mismatchedOwner = Assert.IsAssignableFrom<JsonNode>(method.Invoke(null,
            ["Backend:Scheduler:Enabled", JsonNode.Parse("""{"default":7}""")!.AsObject(), "integer"]));
        Assert.Equal(7, mismatchedOwner.GetValue<int>());
    }

    [Theory]
    [InlineData("object", "{}", true)]
    [InlineData("object", "[]", false)]
    [InlineData("array", "[]", true)]
    [InlineData("array", "{}", false)]
    [InlineData("string", "\"x\"", true)]
    [InlineData("string", "5", false)]
    [InlineData("boolean", "true", true)]
    [InlineData("boolean", "false", true)]
    [InlineData("boolean", "1", false)]
    [InlineData("integer", "5", true)]
    [InlineData("number", "5.5", true)]
    [InlineData("number", "\"5.5\"", false)]
    [InlineData("unknown", "\"x\"", false)]
    public void KnownSettingsPrivateMatches_CoversEveryKind(string kind, string json, bool expected)
    {
        using var document = JsonDocument.Parse(json);
        var node = JsonNode.Parse(document.RootElement.GetRawText())!;
        var method = typeof(KnownSettings).GetMethod("Matches", BindingFlags.NonPublic | BindingFlags.Static)!;

        Assert.Equal(expected, (bool)method.Invoke(null, [node, kind])!);
    }

    [Theory]
    [InlineData("boolean", "false")]
    [InlineData("integer", "0")]
    [InlineData("number", "0")]
    [InlineData("array", "[]")]
    [InlineData("object", "{}")]
    [InlineData("string", "\"\"")]
    [InlineData("unknown", "\"\"")]
    public void KnownSettingsPrivateDefault_CoversEveryKind(string kind, string expected)
    {
        var method = typeof(KnownSettings).GetMethod("Default", BindingFlags.NonPublic | BindingFlags.Static)!;
        var node = Assert.IsAssignableFrom<JsonNode>(method.Invoke(null, ["Missing:Value", new JsonObject(), kind]));

        Assert.Equal(expected, node.ToJsonString());
    }

    [Theory]
    [InlineData("Backend:Modules", true)]
    [InlineData("Backend", true)]
    [InlineData("Backend:Modules:Forum", false)]
    [InlineData("Items", false)]
    [InlineData("Missing", true)]
    [InlineData("Scalar", false)]
    [InlineData("Backend:Missing:Child", true)]
    [InlineData("Scalar:Child", false)]
    public void KnownSettingsPrivateCanTraverse_CoversObjectMissingAndScalarPaths(string path, bool expected)
    {
        var root = JsonNode.Parse("""{"Backend":{"Modules":{"Forum":true}},"Items":[],"Scalar":42}""")!.AsObject();
        var method = typeof(KnownSettings).GetMethod("CanTraverse", BindingFlags.NonPublic | BindingFlags.Static)!;
        var parts = path.Split(':');

        Assert.Equal(expected, (bool)method.Invoke(null, [root, parts])!);
    }

    [Fact]
    public void KnownSettingsPrivateCanTraverseAcceptsAnEmptyPathAtTheRoot()
    {
        var root = new JsonObject();
        var method = typeof(KnownSettings).GetMethod("CanTraverse", BindingFlags.NonPublic | BindingFlags.Static)!;

        Assert.True((bool)method.Invoke(null, [root, Array.Empty<string>()])!);
    }

    [Theory]
    [InlineData("....", true)]
    [InlineData("ab", false)]
    [InlineData("abc", false)]
    [InlineData(".ab", false)]
    [InlineData("ab.", false)]
    [InlineData("abcd", false)]
    [InlineData("abcdef", false)]
    [InlineData("ab....yz", true)]
    [InlineData("plain", false)]
    [InlineData(".plain.", false)]
    public void SettingsPrivateSensitiveMask_CoversEveryShape(string text, bool expected)
    {
        var method = typeof(SettingsChangeExtensions).GetMethod("IsSensitiveMask", BindingFlags.NonPublic | BindingFlags.Static)!;

        Assert.Equal(expected, (bool)method.Invoke(null, [text])!);
    }

    [Theory]
    [InlineData("\"old\"", "\"\"", true, "\"\"")]
    [InlineData("\"old\"", "null", false, null)]
    [InlineData("12", "2.5", true, "2.5")]
    [InlineData("12", "false", false, null)]
    [InlineData("false", "true", true, "true")]
    [InlineData("true", "null", false, null)]
    public void ExistingScalarChangesRequireTheSameJsonKind(string existing, string incoming, bool accepted, string? expected)
    {
        var root = new JsonObject { ["Custom"] = new JsonObject { ["Value"] = JsonNode.Parse(existing) } };
        var original = root.ToJsonString();
        var result = root.PlanChanges("other.json", Values(("custom:value", incoming)));

        Assert.Equal(accepted, result != None);
        if (accepted)
        {
            var changes = result.Match(() => throw new InvalidOperationException(), value => value);
            Assert.Equal(expected, changes["Custom:Value"]!.ToJsonString());
        }
        Assert.Equal(original, root.ToJsonString());
    }

    [Fact]
    public void SensitiveMapRejectsStaleShortMasksAndPreservesBlankExistingValues()
    {
        var root = JsonNode.Parse("""{"ConnectionStrings":{"First":"abc","Second":"other-secret","Numeric":42}}""")!.AsObject();
        var changes = root.PlanChanges("database.json", Values(("ConnectionStrings",
            """{"First":"  ","New":"fresh-secret","Clear":null}""")))
            .Match(() => throw new InvalidOperationException(), value => value);

        Assert.Equal("abc", (string?)changes["ConnectionStrings"]!["First"]);
        Assert.Equal("fresh-secret", (string?)changes["ConnectionStrings"]!["New"]);
        Assert.Null(changes["ConnectionStrings"]!["Clear"]);
        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings", """{"New":"x.y"}"""))));
        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings", """{"New":"...."}"""))));
    }

    [Fact]
    public void KnownSettingsDefaultClonesSchemaValuesAndFallsBackForMissingOwnerProperties()
    {
        var method = typeof(KnownSettings).GetMethod("Default", BindingFlags.NonPublic | BindingFlags.Static)!;
        var schema = JsonNode.Parse("""{"default":{"items":[1]}}""")!.AsObject();
        var result = Assert.IsType<JsonObject>(method.Invoke(null, ["Backend:Scheduler:Missing", schema, "object"]));

        result["items"]![0] = 2;
        Assert.Equal(1, schema["default"]!["items"]![0]!.GetValue<int>());
    }

    [Fact]
    public void KnownSettingsKindHandlesNullEmptyAndMalformedTypeDeclarations()
    {
        var method = typeof(KnownSettings).GetMethod("Kind", BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach (var json in new[] { """{"type":null}""", """{"type":[]}""", """{"type":"null"}""" })
        {
            Assert.Equal(None, (Option<string>)method.Invoke(null, [JsonNode.Parse(json)])!);
        }
        var error = Assert.Throws<TargetInvocationException>(() => method.Invoke(null, [JsonNode.Parse("""{"type":42}""")]));
        Assert.IsType<InvalidOperationException>(error.InnerException);
    }

    [Theory]
    [InlineData("string", "{}")]
    [InlineData("boolean", "[]")]
    [InlineData("integer", "true")]
    [InlineData("integer", "{}")]
    public void KnownSettingsMatchesRejectsNonScalarKinds(string kind, string json)
    {
        var method = typeof(KnownSettings).GetMethod("Matches", BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.False((bool)method.Invoke(null, [JsonNode.Parse(json), kind])!);
        Assert.False((bool)method.Invoke(null, [JsonNode.Parse(json), null])!);
    }

    [Fact]
    public void KnownSettingsPrivateAddMcpFieldsUsesDefaultsAndRejectsMismatchedValues()
    {
        var method = typeof(KnownSettings).GetMethod("AddMcpFields", BindingFlags.NonPublic | BindingFlags.Static)!;
        var emptyFields = new List<KnownSettings.Field>();
        method.Invoke(null, [emptyFields, JsonNode.Parse("""{"Backend":{}}""")!.AsObject()]);
        Assert.False(emptyFields.Single(field => field.Path == "Backend:Mcp:Enabled").Value.GetValue<bool>());

        var root = JsonNode.Parse(
            """{"Backend":{"Accounts":{"ServiceUser":true},"Mcp":{"Enabled":true,"MaxRequestBytes":"invalid","MaxResponseBytes":12,"AllowedOrigins":[]}}}""")!.AsObject();
        var fields = new List<KnownSettings.Field>();

        method.Invoke(null, [fields, root]);

        Assert.True(fields.Single(field => field.Path == "Backend:Mcp:Enabled").Value.GetValue<bool>());
        Assert.Equal(12, fields.Single(field => field.Path == "Backend:Mcp:MaxResponseBytes").Value.GetValue<int>());
        Assert.Empty(fields.Single(field => field.Path == "Backend:Mcp:AllowedOrigins").Value.AsArray());
        Assert.DoesNotContain(fields, field => field.Path == "Backend:Mcp:MaxRequestBytes");

        var existing = new List<KnownSettings.Field>
        {
            new("Backend:Mcp:Enabled", JsonValue.Create(false)!)
        };
        method.Invoke(null, [existing, root]);
        Assert.Equal(4, existing.Count);
        Assert.Single(existing, field => field.Path == "Backend:Mcp:Enabled");
    }

    [Fact]
    public void ModuleStructuredChangesRejectOverlapsButAllowSiblingPaths()
    {
        var fields = new[]
        {
            new ModuleConfigurationField("example.json", "Custom:Options",
                JsonSerializer.SerializeToElement(new { Enabled = false }), value => value.ValueKind == JsonValueKind.Object),
            new ModuleConfigurationField("example.json", "Custom:Items",
                JsonSerializer.SerializeToElement(Array.Empty<string>()), value => value.ValueKind == JsonValueKind.Array)
        };
        var root = JsonNode.Parse("""{"custom":{"options":{"Enabled":false},"items":["old"]}}""")!.AsObject();
        var changes = root.PlanChanges("example.json", Values(
            ("CUSTOM:OPTIONS", """{"Enabled":true}"""), ("custom:items", """["new"]""")), [], fields)
            .Match(() => throw new InvalidOperationException(), value => value);

        Assert.True(changes["custom:options"]!["Enabled"]!.GetValue<bool>());
        Assert.Equal("new", changes["custom:items"]![0]!.GetValue<string>());
        changes["custom:items"]![0] = "changed";
        Assert.Equal("old", root["custom"]!["items"]![0]!.GetValue<string>());
        Assert.Equal(None, root.PlanChanges("example.json", Values(
            ("custom:options", """{"Enabled":true}"""), ("CUSTOM:OPTIONS:Enabled", "true")), [], fields));
        Assert.Equal(None, root.PlanChanges("example.json", Values(("Custom:Options", "[]")), [], fields));
        Assert.Equal(None, root.PlanChanges("example.json", Values(("Custom:Items", "{}")), [], fields));
    }

    [Theory]
    [InlineData("""{"Custom":null}""", true)]
    [InlineData("""{"custom":{}}""", true)]
    [InlineData("""{"Custom":[]}""", false)]
    [InlineData("""{"Custom":{"Nested":false}}""", false)]
    public void ModuleFieldsOnlyTraverseObjectsOrMissingParents(string json, bool expected)
    {
        var field = new ModuleConfigurationField("example.json", "Custom:Nested:Value",
            JsonSerializer.SerializeToElement("fallback"), value => value.ValueKind == JsonValueKind.String);
        var root = JsonNode.Parse(json)!.AsObject();
        var fields = KnownSettings.Fields(root, "example.json", [], [field]);

        Assert.Equal(expected, fields.Count == 1);
        if (expected)
        {
            Assert.Equal("fallback", fields[0].Value.GetValue<string>());
        }
        Assert.Equal(expected, root.PlanChanges("example.json", Values(("Custom:Nested:Value", "\"new\"")), [], [field]) != None);
    }

    [Theory]
    [InlineData("....")]
    [InlineData("a.b")]
    [InlineData("a..b")]
    [InlineData("a...b")]
    [InlineData("ab..yz")]
    public void SensitiveMapRejectsUnknownMasksAtLengthBoundaries(string mask)
    {
        var root = JsonNode.Parse("""{"ConnectionStrings":{"Default":"existing-secret"}}""")!.AsObject();
        var incoming = JsonSerializer.Serialize(new { New = mask });

        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings", incoming))));
    }

    [Fact]
    public void KnownSettingsKindPrefersFirstNonNullTypeAndResolveDoesNotMutateInput()
    {
        var kind = typeof(KnownSettings).GetMethod("Kind", BindingFlags.NonPublic | BindingFlags.Static)!;
        var resolve = typeof(KnownSettings).GetMethod("Resolve", BindingFlags.NonPublic | BindingFlags.Static)!;
        var schema = JsonNode.Parse("""{"type":["null","number","string"]}""")!.AsObject();

        Assert.Equal(Some("number"), (Option<string>)kind.Invoke(null, [schema])!);
        Assert.Same(schema, resolve.Invoke(null, [schema]));
        Assert.Equal("""{"type":["null","number","string"]}""", schema.ToJsonString());
    }

    [Theory]
    [InlineData("""{"First":"new","first":"other"}""")]
    [InlineData("""{"":"secret"}""")]
    [InlineData("""{"Bad:Name":"secret"}""")]
    [InlineData("""{"First":true}""")]
    public void SensitiveMapRejectsInvalidEntriesWithoutChangingOriginal(string incoming)
    {
        var root = JsonNode.Parse("""{"ConnectionStrings":{"First":"original"}}""")!.AsObject();
        var before = root.ToJsonString();

        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings", incoming))));
        Assert.Equal(before, root.ToJsonString());
    }

    [Theory]
    [InlineData("[]", "{}")]
    [InlineData("{}", "[]")]
    [InlineData("[]", "null")]
    [InlineData("{}", "\"text\"")]
    public void StructuredChangesRejectDifferentJsonKindsEvenWhenModuleAcceptsThem(string existing, string incoming)
    {
        var root = new JsonObject { ["Custom"] = JsonNode.Parse(existing) };
        var field = new ModuleConfigurationField("example.json", "Custom",
            JsonSerializer.SerializeToElement(new { }), _ => true);

        Assert.Equal(None, root.PlanChanges("example.json", Values(("Custom", incoming)), [], [field]));
        Assert.Equal(existing, root["Custom"]!.ToJsonString());
    }

    [Fact]
    public void KnownFieldsAndPlannedValuesAreDetachedFromTheirInputs()
    {
        var root = JsonNode.Parse("""{"Custom":{"Items":[{"Name":"old"}]}}""")!.AsObject();
        var field = new ModuleConfigurationField("example.json", "Custom:Items",
            JsonSerializer.SerializeToElement(Array.Empty<object>()), value => value.ValueKind == JsonValueKind.Array);
        var fields = KnownSettings.Fields(root, "EXAMPLE.JSON", [], [field]);
        fields.Single().Value[0]!["Name"] = "field-change";

        var planned = root.PlanChanges("example.json", Values(("custom:items", """[{"Name":"new"}]""")), [], [field])
            .Match(() => throw new InvalidOperationException(), value => value);
        planned["Custom:Items"]![0]!["Name"] = "planned-change";

        Assert.Equal("old", root["Custom"]!["Items"]![0]!["Name"]!.GetValue<string>());
        Assert.Equal("Custom:Items:0:Name:Missing", KnownSettings.ActualPath(root, "custom:items:0:name:Missing"));
        Assert.Equal(None, KnownSettings.FindNode(root, "custom:items:0:name:Missing"));
    }

    [Fact]
    public void SensitiveMapKeepsSameKeyMaskForIdenticalSecretsButRejectsRename()
    {
        var root = JsonNode.Parse("""{"ConnectionStrings":{"First":"ab1234xy","Second":"ab1234xy"}}""")!.AsObject();
        var sameKey = root.PlanChanges("database.json", Values(("ConnectionStrings", """{"first":"ab....xy"}""")))
            .Match(() => throw new InvalidOperationException(), value => value);

        Assert.Equal("ab1234xy", sameKey["ConnectionStrings"]!["first"]!.GetValue<string>());
        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings", """{"Renamed":"ab....xy"}"""))));
    }

    [Fact]
    public void SensitiveMapRejectsCollidingMasksEvenForTheOriginalKeyButAllowsBlank()
    {
        var root = JsonNode.Parse("""{"ConnectionStrings":{"First":"ab1234xy","Second":"ab5678xy"}}""")!.AsObject();
        var original = root.ToJsonString();

        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings", """{"First":"ab....xy"}"""))));
        Assert.Equal(None, root.PlanChanges("database.json", Values(("ConnectionStrings", """{"Renamed":"ab....xy"}"""))));
        var changes = root.PlanChanges("database.json", Values(("ConnectionStrings", """{"first":" ","Second":null}""")))
            .Match(() => throw new InvalidOperationException(), value => value);
        Assert.Equal("ab1234xy", changes["ConnectionStrings"]!["first"]!.GetValue<string>());
        Assert.Null(changes["ConnectionStrings"]!["Second"]);
        Assert.Equal(original, root.ToJsonString());
    }

    [Theory]
    [InlineData("Custom:Items", "[]")]
    [InlineData("Custom:Options", "{}")]
    public void UnknownStructuredValuesCannotBeReplacedWithoutAField(string path, string incoming)
    {
        var root = JsonNode.Parse("""{"Custom":{"Items":[1],"Options":{"Enabled":true}}}""")!.AsObject();
        var original = root.ToJsonString();

        Assert.Equal(None, root.PlanChanges("other.json", Values((path, incoming))));
        Assert.Equal(original, root.ToJsonString());
    }

    [Fact]
    public void ArrayTraversalSupportsNestedScalarChangesButRejectsNullAndOutOfBoundsEntries()
    {
        var root = JsonNode.Parse("""{"Items":[{"Name":"old"},null,["nested"]]}""")!.AsObject();
        var changes = root.PlanChanges("other.json", Values(
            ("items:0:name", "\"new\""), ("ITEMS:2:0", "\"updated\"")))
            .Match(() => throw new InvalidOperationException(), value => value);

        Assert.Equal("new", changes["Items:0:Name"]!.GetValue<string>());
        Assert.Equal("updated", changes["Items:2:0"]!.GetValue<string>());
        Assert.Equal(None, root.PlanChanges("other.json", Values(("Items:1", "\"new\""))));
        Assert.Equal(None, root.PlanChanges("other.json", Values(("Items:3", "\"new\""))));
        Assert.Equal("old", root["Items"]![0]!["Name"]!.GetValue<string>());
    }

    [Theory]
    [InlineData("\"old\"", "[]")]
    [InlineData("\"old\"", "{}")]
    [InlineData("123", "\"123\"")]
    [InlineData("123", "null")]
    [InlineData("true", "1")]
    [InlineData("false", "{}")]
    public void ScalarChangesRejectIncompatibleKindsWithoutMutatingTheDocument(string existing, string incoming)
    {
        var root = new JsonObject { ["Value"] = JsonNode.Parse(existing) };
        var before = root.ToJsonString();

        Assert.Equal(None, root.PlanChanges("other.json", Values(("Value", incoming))));
        Assert.Equal(before, root.ToJsonString());
    }

    [Fact]
    public void DuplicateModuleDescriptorsKeepTheFirstFieldAndRejectChildEdits()
    {
        var fields = new[]
        {
            new ModuleConfigurationField("example.json", "Options", JsonSerializer.SerializeToElement(new { Enabled = true }),
                value => value.ValueKind == JsonValueKind.Object),
            new ModuleConfigurationField("EXAMPLE.JSON", "options", JsonSerializer.SerializeToElement(new { Enabled = false }),
                value => value.ValueKind == JsonValueKind.Object)
        };
        var root = new JsonObject();
        var listed = KnownSettings.Fields(root, "example.json", [], fields);

        Assert.True(Assert.Single(listed).Value["Enabled"]!.GetValue<bool>());
        Assert.Equal(None, root.PlanChanges("example.json", Values(("Options:Enabled", "false")), [], fields));
        Assert.NotEqual(None, root.PlanChanges("example.json", Values(("options", """{"Enabled":false}""")), [], fields));
    }

    [Fact]
    public void SensitiveMapPreservesUniqueRenamedMaskAndDistinguishesLiteralDots()
    {
        var root = JsonNode.Parse("""{"ConnectionStrings":{"Old":"ab1234xy"}}""")!.AsObject();
        var changes = root.PlanChanges("database.json", Values(("ConnectionStrings",
            """{"Renamed":"ab....xy","Literal":"a.b.c","Clear":null}""")))
            .Match(() => throw new InvalidOperationException(), value => value);

        Assert.Equal("ab1234xy", changes["ConnectionStrings"]!["Renamed"]!.GetValue<string>());
        Assert.Equal("a.b.c", changes["ConnectionStrings"]!["Literal"]!.GetValue<string>());
        Assert.Null(changes["ConnectionStrings"]!["Clear"]);
        Assert.Equal("ab1234xy", root["ConnectionStrings"]!["Old"]!.GetValue<string>());
    }
}
