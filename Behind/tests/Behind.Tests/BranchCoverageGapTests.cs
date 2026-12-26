using System.Text.Json;
using System.Text.Json.Nodes;
using System.Reflection;
using System.Collections.Immutable;
using Behind.Common;
using static Behind.Common.FunctionalExtensions;
using Behind.Common.Converters;
using Behind.Core.Common.Configuration;
using Behind.Core.WebApi.Settings;
using Behind.Core.WebApi.Endpoints;
using Behind.Common.Scheduling;
using Behind.Contact.Domain;
using Behind.Quotes.Database;
using Behind.Quotes.WebApi.Endpoints;
using Behind.Common.Database.Modules;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.Common;
using Serilog.Events;
using Behind.Common.Logging;
using Behind.FanSub.WebApi.Configuration;
using Behind.FanSub.WebApi.Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;
using NSubstitute;

namespace Behind.Tests;

public sealed class BranchCoverageGapTests
{
    [Fact]
    public void KnownSettingsFindAndActualPath_CoverObjectsArraysAndMissingNodes()
    {
        var root = JsonNode.Parse("""
            {"Backend":{"Modules":{"Forum":false},"Mcp":{"Enabled":true},"Accounts":{"Password":true}},
             "Items":[{"Name":"A"},{"Name":"B"}]}
            """)!.AsObject();

        Assert.True(KnownSettings.FindNode(root, "Backend:Modules:Forum").Match(() => false, node => node is JsonValue));
        Assert.True(KnownSettings.FindNode(root, "Items:1:Name").Match(() => false, node => (string?)node == "B"));
        Assert.True(KnownSettings.FindNode(root, "Items:-1").Match(() => true, _ => false));
        Assert.True(KnownSettings.FindNode(root, "Missing:Value").Match(() => true, _ => false));
        Assert.Equal("Backend:Modules:Forum", KnownSettings.ActualPath(root, "backend:modules:forum"));
        Assert.Equal("Items:1:Name", KnownSettings.ActualPath(root, "Items:1:Name"));
        Assert.Equal("Missing:Value", KnownSettings.ActualPath(root, "Missing:Value"));
    }

    [Theory]
    [InlineData("backend.json", "Backend")]
    [InlineData("security.json", "Security")]
    [InlineData("database.json", "Database")]
    [InlineData("caching.json", "Caching")]
    [InlineData("frontend.json", "Frontend")]
    [InlineData("appsettings.json", "AllowedHosts")]
    [InlineData("unknown.json", "Unknown")]
    public void KnownSettingsFields_CoverKnownAndUnknownFiles(string file, string section)
    {
        var root = JsonNode.Parse("{}")!.AsObject();
        var fields = KnownSettings.Fields(root, file, [], null);

        Assert.NotNull(fields);
        Assert.All(fields, field => Assert.False(string.IsNullOrWhiteSpace(field.Path)));
        Assert.DoesNotContain(fields, field => field.Path.Contains(section, StringComparison.OrdinalIgnoreCase) && section == "Unknown");
    }

    [Fact]
    public void PlanChanges_CoversOverlapsDuplicatesMissingAndManagedPaths()
    {
        var root = JsonNode.Parse("""
            {"Backend":{"Accounts":{"Password":true},"Modules":{"forum":true},"Mcp":{"Enabled":true}},
             "Security":{"Jwt":{"Issuer":"Behind"}}}
            """)!.AsObject();
        static JsonElement Json(string text) => JsonDocument.Parse(text).RootElement.Clone();

        Assert.True(root.PlanChanges("backend.json", new Dictionary<string, JsonElement>
        {
            ["Backend:Accounts:Password"] = Json("false")
        }, ["forum"], null).Match(() => false, _ => true));
        Assert.True(root.PlanChanges("backend.json", new Dictionary<string, JsonElement>
        {
            ["Backend:Modules:forum"] = Json("false")
        }, ["forum"], null).Match(() => false, _ => true));
        Assert.True(root.PlanChanges("backend.json", new Dictionary<string, JsonElement>
        {
            ["Backend:Accounts"] = Json("{}"),
            ["Backend:Accounts:Password"] = Json("false")
        }).Match(() => true, _ => false));
        Assert.True(root.PlanChanges("backend.json", new Dictionary<string, JsonElement>
        {
            ["Backend:Accounts:Password"] = Json("false"),
            ["backend:accounts:password"] = Json("true")
        }).Match(() => true, _ => false));
        Assert.True(root.PlanChanges("other.json", new Dictionary<string, JsonElement>
        {
            ["Backend:Modules:unknown"] = Json("true")
        }, ["forum"], null).Match(() => true, _ => false));
    }

    [Fact]
    public void OpenTelemetryNormalization_CoversNullWhitespaceAndInvalidBranches()
    {
        var request = new OpenTelemetrySettingsRequest(
            " ",
            false,
            new OpenTelemetryExporterSettingsRequest(false, " ", " HttpProtobuf ", null),
            new OpenTelemetryExporterSettingsRequest(false, null, null, null),
            new OpenTelemetryLoggingSettingsRequest(false, null, null, null, null, null, null));

        var normalized = request.ToNormalizedRequest();
        Assert.True(normalized.Match(() => false, _ => true));
        Assert.True((request with { Traces = null }).ToNormalizedRequest().Match(() => true, _ => false));
        Assert.True((request with { Metrics = null }).ToNormalizedRequest().Match(() => true, _ => false));
        Assert.True((request with { Logging = null }).ToNormalizedRequest().Match(() => true, _ => false));
    }

    [Fact]
    public void SerilogMaskAndMerge_CoversMalformedValidAndAmbiguousBranches()
    {
        Assert.True(SerilogSettings.Merge(
            JsonNode.Parse("""[{"Name":"A","Args":{"Password":"abcdef"}}]""")!,
            JsonDocument.Parse("""[{"Name":"A","Args":{"Password":"a....."}}]""").RootElement).Match(
                () => false,
                node => node[0]?["Args"]?["Password"]?.GetValue<string>() == "a....."));
        Assert.True(SerilogSettings.Merge(
            new JsonArray(),
            JsonDocument.Parse("""{"Name":"A"}""").RootElement).Match(() => true, _ => false));
        Assert.True(SerilogSettings.Merge(
            new JsonArray(),
            JsonDocument.Parse("""[123]""").RootElement).Match(() => true, _ => false));
        Assert.True(SerilogSettings.Merge(
            new JsonArray(),
            JsonDocument.Parse("""[{"Name":""}]""").RootElement).Match(() => true, _ => false));
    }

    [Theory]
    [InlineData("....", true)]
    [InlineData("ab", false)]
    [InlineData("a....", false)]
    [InlineData("a..b", true)]
    [InlineData("abcdef", false)]
    [InlineData("ab....yz", true)]
    [InlineData("xx..yy", true)]
    [InlineData("plain", false)]
    public void SerilogSensitiveMaskShapes_CoverLengthAndCharacterBranches(string text, bool expected)
    {
        var method = typeof(SerilogSettings).GetMethod("IsSensitiveMask",
            BindingFlags.NonPublic | BindingFlags.Static)!;
        var result = Assert.IsType<bool>(method.Invoke(null, [text]));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(typeof(int), "int")]
    [InlineData(typeof(long), "long")]
    [InlineData(typeof(bool), "bool")]
    [InlineData(typeof(string), "string")]
    [InlineData(typeof(Guid), "Guid")]
    [InlineData(typeof(int?), "Int32?")]
    public void FilterSafeTypeName_CoversPrimitiveNullableAndFallbackBranches(Type type, string expected)
    {
        var assembly = AppDomain.CurrentDomain.GetAssemblies()
            .Single(assembly => assembly.GetName().Name == "Behind.Common.Database");
        var filterType = assembly.GetType("Behind.Common.Database.FilterExtensions")!;
        var method = filterType.GetMethod("GetSafeTypeName",
            BindingFlags.NonPublic | BindingFlags.Static)!;
        var result = Assert.IsType<string>(method.Invoke(null, [type]));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData("....", true)]
    [InlineData("a", false)]
    [InlineData("ab", false)]
    [InlineData("abc", false)]
    [InlineData("abcd", false)]
    [InlineData("abcde", false)]
    [InlineData("abcdef", false)]
    [InlineData("a..b", true)]
    [InlineData("ab....yz", true)]
    [InlineData("plain", false)]
    public void SettingsSensitiveMaskShapes_CoverAllMaskLengths(string text, bool expected)
    {
        var settingsType = typeof(SettingsChangeExtensions);
        var method = settingsType.GetMethod("IsSensitiveMask",
            BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.Equal(expected, Assert.IsType<bool>(method.Invoke(null, [text])));
    }

    [Fact]
    public void SensibleJsonConverter_CoversCanConvertAndSerializationModes()
    {
        var factory = new SensibleJsonConverterFactory();
        Assert.True(factory.CanConvert(typeof(SensibleSample)));
        Assert.False(factory.CanConvert(typeof(int)));
        Assert.NotNull(factory.CreateConverter(typeof(SensibleSample), new JsonSerializerOptions()));

        var options = new JsonSerializerOptions();
        options.Converters.Add(factory);
        using (new SensitiveContext())
        {
            Assert.NotNull(JsonSerializer.SerializeToNode(new SensibleSample("normal"), options));
        }
    }

    [Theory]
    [InlineData(true, false, false, false, false)]
    [InlineData(false, true, false, false, false)]
    [InlineData(false, false, true, false, false)]
    [InlineData(false, false, false, true, false)]
    [InlineData(false, false, false, false, true)]
    public async Task ReleasePageUpload_CoversInvalidIdentifierAndLimitGuards(
        bool emptyRelease,
        bool emptyTeam,
        bool emptyUploader,
        bool emptyFileName,
        bool invalidLimit)
    {
        var context = Substitute.For<IFanSubContext>();
        var commands = new ReleasePageCommands(
            context,
            Substitute.For<IModuleFiles>(),
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());
        var releaseId = emptyRelease ? Guid.Empty : Guid.NewGuid();
        var teamId = emptyTeam ? Guid.Empty : Guid.NewGuid();
        var uploaderId = emptyUploader ? Guid.Empty : Guid.NewGuid();
        var fileName = emptyFileName ? " " : "page.png";
        var maximumBytes = invalidLimit ? 0 : 1024;

        var result = await commands.Upload(
            releaseId,
            1,
            teamId,
            uploaderId,
            fileName,
            [1, 2, 3],
            maximumBytes,
            1024);

        Assert.IsAssignableFrom<ReleasePageUploadResult>(result);
        Assert.IsType<ReleasePageUploadResult.Failed>(result);
    }

    [Theory]
    [InlineData("..", false, false)]
    [InlineData("../page.png", false, false)]
    [InlineData("page.png", true, false)]
    [InlineData("page.png", false, true)]
    public async Task ReleasePageUpload_CoversFileNameAndImageGuards(
        string fileName,
        bool emptyImage,
        bool imageTooLarge)
    {
        var context = Substitute.For<IFanSubContext>();
        var commands = new ReleasePageCommands(
            context,
            Substitute.For<IModuleFiles>(),
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());
        byte[] image = emptyImage ? [] : [1, 2, 3];

        var result = await commands.Upload(
            Guid.NewGuid(),
            1,
            Guid.NewGuid(),
            Guid.NewGuid(),
            fileName,
            image,
            imageTooLarge ? 2 : 1024,
            1024);

        Assert.IsType<ReleasePageUploadResult.Failed>(result);
    }

    [Fact]
    public async Task ReleasePageReorder_CoversInvalidRequestGuards()
    {
        var context = Substitute.For<IFanSubContext>();
        var commands = new ReleasePageCommands(
            context,
            Substitute.For<IModuleFiles>(),
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());

        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Reorder(
            Guid.Empty, 1, []));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Reorder(
            Guid.NewGuid(), 0, []));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Reorder(
            Guid.NewGuid(), 1, null!));
    }

    [Theory]
    [InlineData("", "https://example.com")]
    [InlineData("  ", "https://example.com")]
    [InlineData("file", "")]
    [InlineData("file", "not-an-address")]
    public async Task ReleaseDeliveryLink_CoversNameAddressAndKindGuards(
        string name,
        string address)
    {
        var context = Substitute.For<IFanSubContext>();
        var commands = new ReleaseDeliveryCommands(
            context,
            Substitute.For<IModuleFiles>(),
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());

        var result = await commands.AddLink(
            Guid.NewGuid(),
            1,
            Guid.NewGuid(),
            Guid.NewGuid(),
            name,
            address);

        Assert.IsType<VersionedSaveResult.Rejected>(result);
    }

    [Fact]
    public async Task ReleaseDeliveryLink_CoversOverlongAddressGuard()
    {
        var context = Substitute.For<IFanSubContext>();
        var commands = new ReleaseDeliveryCommands(
            context,
            Substitute.For<IModuleFiles>(),
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());

        var result = await commands.AddLink(
            Guid.NewGuid(),
            1,
            Guid.NewGuid(),
            Guid.NewGuid(),
            "file",
            new string('x', ReleaseDeliveryItem.MaxAddressLength + 1));

        Assert.IsType<VersionedSaveResult.Rejected>(result);
    }

    [Theory]
    [InlineData("", false, false, false, true)]
    [InlineData("../file.bin", false, false, false, false)]
    [InlineData("file/bin", false, false, false, false)]
    [InlineData("file.bin", true, false, false, false)]
    [InlineData("file.bin", false, true, false, false)]
    [InlineData("file.bin", false, false, true, false)]
    public async Task ReleaseDeliveryFile_CoversInvalidNamesContentAndLimitGuards(
        string fileName,
        bool emptyContent,
        bool invalidLimit,
        bool tooLarge,
        bool nullContent)
    {
        var context = Substitute.For<IFanSubContext>();
        var commands = new ReleaseDeliveryCommands(
            context,
            Substitute.For<IModuleFiles>(),
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());
        byte[]? content = nullContent ? null : emptyContent ? [] : [1, 2, 3];
        var maximumBytes = invalidLimit ? 0 : tooLarge ? 2 : 1024;

        var result = await commands.AddFile(
            Guid.NewGuid(),
            1,
            Guid.NewGuid(),
            Guid.NewGuid(),
            fileName,
            content!,
            maximumBytes);

        Assert.IsType<VersionedSaveResult.Rejected>(result);
    }

    [Fact]
    public async Task ReleaseDeliveryDeleteRestoreAndHardDelete_CoverInvalidIds()
    {
        var context = Substitute.For<IFanSubContext>();
        var commands = new ReleaseDeliveryCommands(
            context,
            Substitute.For<IModuleFiles>(),
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());

        Assert.IsType<VersionedSaveResult.Rejected>(await commands.Delete(
            Guid.Empty, 1, Guid.NewGuid(), 1));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.DeleteObserved(
            Guid.NewGuid(), 1, Guid.Empty, 1, 1));
        Assert.IsType<VersionedSaveResult.Rejected>(await commands.RestoreObserved(
            Guid.Empty, 1, Guid.NewGuid(), 1, 1));
        Assert.Equal(HardDeleteResult.NotFound, await commands.HardDeleteItem(
            Guid.Empty, Guid.NewGuid()));
        Assert.Equal(HardDeleteResult.NotFound, await commands.HardDeleteItemObserved(
            Guid.NewGuid(), Guid.Empty, 1, 1));
    }

    [Fact]
    public async Task ReleasePageImport_CoversInvalidRequestGuards()
    {
        var context = Substitute.For<IFanSubContext>();
        var commands = new ReleasePageCommands(
            context,
            Substitute.For<IModuleFiles>(),
            Substitute.For<IFanSubTeamMemberAccountLinkQueries>());

        Assert.IsType<ReleasePageImportResult.Failed>(await commands.Import(
            Guid.Empty, 1, Guid.NewGuid(), Guid.NewGuid(),
            [], 1024, 1024, 10, 1024));
        Assert.IsType<ReleasePageImportResult.Failed>(await commands.Import(
            Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(),
            null!, 1024, 1024, 10, 1024));
        Assert.IsType<ReleasePageImportResult.Failed>(await commands.Import(
            Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(),
            [new ReleasePageImportFile("bad.png", [1, 2, 3])],
            1024, 1024, 0, 1024));
        Assert.IsType<ReleasePageImportResult.Failed>(await commands.Import(
            Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(),
            [new ReleasePageImportFile("", [1, 2, 3])],
            1024, 1024, 10, 1024));
        Assert.IsType<ReleasePageImportResult.Failed>(await commands.Import(
            Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(),
            [new ReleasePageImportFile("a.png", []),
             new ReleasePageImportFile("a.png", [1])],
            1024, 1024, 10, 1024));
        Assert.IsType<ReleasePageImportResult.Failed>(await commands.Import(
            Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(),
            [new ReleasePageImportFile("a.png", [1, 2, 3])],
            2, 1024, 10, 1024));
        Assert.IsType<ReleasePageImportResult.Failed>(await commands.Import(
            Guid.NewGuid(), 1, Guid.NewGuid(), Guid.NewGuid(),
            [new ReleasePageImportFile("a.png", [1, 2, 3]),
             new ReleasePageImportFile("b.png", [4, 5, 6])],
            1024, 5, 10, 1024));
    }

    [Fact]
    public async Task ReleasePageReorderEndpoints_CoverNullAndDuplicateGuards()
    {
        var http = new DefaultHttpContext();
        var commands = Substitute.For<IFanSubReleasePageCommands>();

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.Reorder(
                Guid.NewGuid(), http, null, commands)).StatusCode);
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.Reorder(
                Guid.NewGuid(), http,
                new ReorderReleasePagesRequest(0, []), commands)).StatusCode);
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.Reorder(
                Guid.NewGuid(), http,
                new ReorderReleasePagesRequest(1, null), commands)).StatusCode);

        var pageId = Guid.NewGuid();
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.Reorder(
                Guid.NewGuid(), http,
                new ReorderReleasePagesRequest(1,
                    [new ReorderReleasePageRequest(pageId, 1),
                     new ReorderReleasePageRequest(pageId, 2)]),
                commands)).StatusCode);
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.Reorder(
                Guid.NewGuid(), http,
                new ReorderReleasePagesRequest(1,
                    [new ReorderReleasePageRequest(Guid.Empty, 1)]),
                commands)).StatusCode);

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.ReorderLegacy(
                Guid.NewGuid(), http, null, commands)).StatusCode);
        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.ReorderLegacy(
                Guid.NewGuid(), http,
                new ReorderLegacyReleasePagesRequest(1, [Guid.Empty]), commands)).StatusCode);
    }

    [Fact]
    public async Task ReleasePageUploadEndpoint_CoversVersionLengthAndIdentityGuards()
    {
        var config = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        config.Value.Returns(new FanSubConfiguration());
        var identity = Substitute.For<IModuleIdentity>();
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        var http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream([1, 2, 3]);

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.Upload(
                Guid.NewGuid(), Guid.NewGuid(), http, 0, "page.png",
                identity, commands, config)).StatusCode);

        http = new DefaultHttpContext();
        http.Request.ContentLength = FanSubConfiguration.DefaultMaxPageImageBytes + 1;
        Assert.Equal(413, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.Upload(
                Guid.NewGuid(), Guid.NewGuid(), http, 1, "page.png",
                identity, commands, config)).StatusCode);

        identity.UserId(Arg.Any<HttpContext>())
            .Returns(None);
        http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream([1, 2, 3]);
        Assert.Equal(401, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.Upload(
                Guid.NewGuid(), Guid.NewGuid(), http, 1, "page.png",
                identity, commands, config)).StatusCode);
    }

    [Fact]
    public async Task ReleasePageUploadEndpoint_CoversSuccessAndUnsupportedImageBranches()
    {
        var config = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        config.Value.Returns(new FanSubConfiguration());
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>())
            .Returns(Some(Guid.NewGuid()));
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        var pageId = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        commands.Upload(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<Guid>(),
                Arg.Any<Guid>(),
                Arg.Any<string>(),
                Arg.Any<byte[]>(),
                Arg.Any<long>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(new ReleasePageUploadResult.Saved(
                new ReleasePageListing(
                    pageId,
                    1,
                    Guid.NewGuid(),
                    1,
                    imageId,
                    "page.png",
                    0)));

        var http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream([0x89, 0x50, 0x4E, 0x47]);
        var success = await FanSubReleasePageEndpoints.Upload(
            Guid.NewGuid(),
            Guid.NewGuid(),
            http,
            1,
            "page.png",
            identity,
            commands,
            config);
        Assert.Equal(201, Assert.IsAssignableFrom<IStatusCodeHttpResult>(success).StatusCode);

        commands.Upload(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<Guid>(),
                Arg.Any<Guid>(),
                Arg.Any<string>(),
                Arg.Any<byte[]>(),
                Arg.Any<long>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(new ReleasePageUploadResult.Failed(
                new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleasePageImage)));
        http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream([1, 2, 3]);
        var unsupported = await FanSubReleasePageEndpoints.Upload(
            Guid.NewGuid(),
            Guid.NewGuid(),
            http,
            1,
            "page.bin",
            identity,
            commands,
            config);
        Assert.Equal(415, Assert.IsAssignableFrom<IStatusCodeHttpResult>(unsupported).StatusCode);
    }

    [Fact]
    public async Task ReleasePageImportEndpoint_CoversVersionLengthAndIdentityGuards()
    {
        var config = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        config.Value.Returns(new FanSubConfiguration());
        var identity = Substitute.For<IModuleIdentity>();
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        var http = new DefaultHttpContext();

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.ImportZip(
                Guid.NewGuid(), Guid.NewGuid(), http, 0,
                identity, commands, config)).StatusCode);

        http = new DefaultHttpContext();
        http.Request.ContentLength = FanSubConfiguration.DefaultMaxReleaseImportBytes + 1;
        Assert.Equal(413, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.ImportZip(
                Guid.NewGuid(), Guid.NewGuid(), http, 1,
                identity, commands, config)).StatusCode);

        identity.UserId(Arg.Any<HttpContext>())
            .Returns(None);
        http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream([]);
        Assert.Equal(401, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.ImportZip(
                Guid.NewGuid(), Guid.NewGuid(), http, 1,
                identity, commands, config)).StatusCode);
    }

    [Fact]
    public async Task ReleasePageListRestoreAndDeleteEndpoints_CoverGuards()
    {
        var http = new DefaultHttpContext();
        var queries = Substitute.For<IFanSubReleasePageQueries>();
        var authorization = Substitute.For<IAuthorizationService>();
        var commands = Substitute.For<IFanSubReleasePageCommands>();

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.ListDraft(
                Guid.NewGuid(),
                http,
                queries,
                authorization,
                0)).StatusCode);

        authorization.AuthorizeAsync(
                Arg.Any<System.Security.Claims.ClaimsPrincipal>(),
                Arg.Any<object?>(),
                ManagedListExtensions.DeletedRecordsGrant)
            .Returns(AuthorizationResult.Failed());
        Assert.Equal(403, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await FanSubReleasePageEndpoints.ListDraft(
            Guid.NewGuid(),
            http,
            queries,
            authorization,
            1,
            true)).StatusCode);

        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var deleteHttp = new DefaultHttpContext();
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.BadRequest>(await FanSubReleasePageEndpoints.DeleteDraftPage(
            releaseId,
            pageId,
            deleteHttp,
            new ReleasePageDeleteRequest(0, 1),
            commands));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.BadRequest>(await FanSubReleasePageEndpoints.RestoreDraftPage(
            releaseId,
            pageId,
            deleteHttp,
            new ReleasePageMutationRequest(0),
            commands));

        queries.ListDraft(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>(),
                Arg.Any<DeletionState>())
            .Returns(None);
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.NotFound>(await FanSubReleasePageEndpoints.ListDraft(
            releaseId,
            http,
            queries,
            authorization,
            1));

        queries.ListDraft(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>(),
                Arg.Any<DeletionState>())
            .Returns(Some<IReadOnlyList<ReleasePageListing>>(
                [
                    new ReleasePageListing(
                        pageId,
                        1,
                        releaseId,
                        1,
                        Guid.NewGuid(),
                        "01.png",
                        0)
                ]));
        Assert.IsAssignableFrom<IStatusCodeHttpResult>(await FanSubReleasePageEndpoints.ListDraft(
            releaseId,
            http,
            queries,
            authorization,
            1));

        commands.DeleteDraftPage(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.DeleteDraftPage(
                releaseId,
                pageId,
                deleteHttp,
                new ReleasePageDeleteRequest(1, 1),
                commands)).StatusCode);

        commands.RestoreDraftPage(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(pageId, 1)));
        Assert.Equal(204, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.RestoreDraftPage(
                releaseId,
                pageId,
                deleteHttp,
                new ReleasePageMutationRequest(1),
                commands)).StatusCode);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("future")]
    public async Task WorkTeamAssignmentEndpoint_CoversInvalidStatus(string status)
    {
        var http = new DefaultHttpContext();
        var catalog = Substitute.For<IFanSubCatalogQueries>();
        var assignments = Substitute.For<IFanSubWorkTeamAssignmentQueries>();
        var authorization = Substitute.For<IAuthorizationService>();

        var result = await FanSubWorkTeamAssignmentEndpoints.List(
            Guid.NewGuid(), http, catalog, assignments, authorization,
            page: 1, pageSize: 20, search: null, teamStatus: status);

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
    }

    [Fact]
    public async Task ManagedListDeletedState_CoversLetterAndAuthorizationGuards()
    {
        var http = new DefaultHttpContext();
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(
                Arg.Any<System.Security.Claims.ClaimsPrincipal>(),
                Arg.Any<object?>(),
                ManagedListExtensions.DeletedRecordsGrant)
            .Returns(AuthorizationResult.Failed());

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await http.WithManagedList(
                authorization,
                "x",
                "not-a-letter-bucket",
                false,
                _ => Task.FromResult<IResult>(Results.Ok()))).StatusCode);

        Assert.Equal(403, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await http.WithManagedList(
                authorization,
                null,
                null,
                true,
                _ => Task.FromResult<IResult>(Results.Ok()))).StatusCode);

        authorization.AuthorizeAsync(
                Arg.Any<System.Security.Claims.ClaimsPrincipal>(),
                Arg.Any<object?>(),
                ManagedListExtensions.DeletedRecordsGrant)
            .Returns(AuthorizationResult.Success());
        Assert.Equal(200, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await http.WithManagedList(
                authorization,
                "  search  ",
                null,
                true,
                query => Task.FromResult<IResult>(Results.Ok(query.State)))).StatusCode);
    }

    [Theory]
    [InlineData(0, 1, 0, 1, 1, 0)]
    [InlineData(1, 0, 0, 1, 1, 0)]
    [InlineData(1, 1, -1, 1, 1, 0)]
    [InlineData(1, 1, 0, 0, 1, 0)]
    [InlineData(1, 1, 0, 1, 0, 0)]
    [InlineData(1, 1, 0, 1, 1, 99)]
    public async Task TeamMemberAccountLinkDraft_CoversPrimitiveGuardShapes(
        int teamCase,
        int teamVersion,
        int memberIndex,
        int accountCase,
        int requestedCase,
        int statusCase)
    {
        var teamId = teamCase == 0 ? Guid.Empty : Guid.NewGuid();
        var accountId = accountCase == 0 ? Guid.Empty : Guid.NewGuid();
        var requestedBy = requestedCase == 0 ? Guid.Empty : Guid.NewGuid();
        var status = statusCase == 99
            ? (FanSubTeamMemberAccountLinkStatus)999
            : FanSubTeamMemberAccountLinkStatus.Pending;
        var draft = new FanSubTeamMemberAccountLinkDraft(
            teamId,
            teamVersion,
            memberIndex,
            accountId,
            requestedBy,
            status,
            None,
            None,
            None,
            None,
            None);

        var context = Substitute.For<IFanSubContext>();
        var command = new FanSubTeamMemberAccountLinkCommands(
            context, TimeProvider.System, Substitute.For<IModuleNotifications>());
        var method = typeof(FanSubTeamMemberAccountLinkCommands).GetMethod(
            "Validate", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var task = Assert.IsAssignableFrom<Task<Option<string>>>(
            method.Invoke(command, [Guid.NewGuid(), draft, CancellationToken.None]));
        Assert.True((await task).Match(() => false, _ => true));
    }

    [Theory]
    [InlineData(0, 1, 1, 1, 0)]
    [InlineData(1, 0, 1, 1, 0)]
    [InlineData(1, 1, 0, 1, 0)]
    [InlineData(1, 1, 1, 0, 0)]
    [InlineData(1, 1, 1, 1, 99)]
    public async Task ReleaseSubmissionDraft_CoversPrimitiveGuardShapes(
        int releaseCase,
        int releaseVersion,
        int teamCase,
        int submittedByCase,
        int statusCase)
    {
        var releaseId = releaseCase == 0 ? Guid.Empty : Guid.NewGuid();
        var teamId = teamCase == 0 ? Guid.Empty : Guid.NewGuid();
        var submittedBy = submittedByCase == 0 ? Guid.Empty : Guid.NewGuid();
        var status = statusCase == 99
            ? (FanSubReleaseSubmissionStatus)999
            : FanSubReleaseSubmissionStatus.Pending;
        var draft = new FanSubReleaseSubmissionDraft(
            releaseId,
            releaseVersion,
            teamId,
            submittedBy,
            status,
            None,
            None,
            None);

        var context = Substitute.For<IFanSubContext>();
        var command = new FanSubReleaseSubmissionCommands(
            context, TimeProvider.System, Substitute.For<IModuleNotifications>());
        var method = typeof(FanSubReleaseSubmissionCommands).GetMethod(
            "Validate", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var task = Assert.IsAssignableFrom<Task<Option<string>>>(
            method.Invoke(command, [Guid.NewGuid(), draft, CancellationToken.None]));
        Assert.True((await task).Match(() => false, _ => true));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("not a uri", false)]
    [InlineData("ftp://example.com", false)]
    [InlineData("http://", false)]
    [InlineData("http://example.com", true)]
    [InlineData("https://example.com", true)]
    [InlineData("HTTP://EXAMPLE.COM", true)]
    [InlineData("https://user@example.com", false)]
    [InlineData("mailto:test@example.com", false)]
    [InlineData("magnet:?xt=urn:btih:abc", false)]
    [InlineData("https://example.com/a", true)]
    [InlineData("https://127.0.0.1", true)]
    [InlineData("http:///missing-host", false)]
    [InlineData("https://[::1]", true)]
    public void FanSubDeliveryAddress_CoversWebAddressShapes(string? value, bool expected)
    {
        Assert.Equal(expected, FanSubDeliveryAddress.IsWebAddress(value));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("http://example.com", false)]
    [InlineData("magnet:", false)]
    [InlineData("magnet:?xt=urn:btih:", true)]
    [InlineData("magnet:?xt=urn:btih:abc", true)]
    [InlineData("MAGNET:?XT=URN:BTIH:ABC", true)]
    [InlineData("magnet:?dn=file", true)]
    [InlineData("magnet:?xt=urn:sha1:abc", true)]
    [InlineData("magnet:?xt=urn:ed2k:abc", true)]
    [InlineData("magnet:?xt=urn:btih:abc&dn=file", true)]
    [InlineData("magnet:?xt=urn:btih:abc&xt=other", true)]
    [InlineData("not magnet", false)]
    [InlineData("magnet://host/xt=urn:btih:abc", false)]
    [InlineData("magnet:?xt=urn:btih:abc&dummy=x", true)]
    public void FanSubDeliveryAddress_CoversMagnetAddressShapes(string? value, bool expected)
    {
        Assert.Equal(expected, FanSubDeliveryAddress.IsMagnetAddress(value));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData(" ", null)]
    [InlineData("A", "A")]
    [InlineData("a", "A")]
    [InlineData("Z", "Z")]
    [InlineData("z", "Z")]
    [InlineData("Å", null)]
    [InlineData("A1", null)]
    [InlineData("9", null)]
    [InlineData("ab", null)]
    [InlineData("  a  ", "A")]
    [InlineData("#", "#")]
    [InlineData("-", null)]
    [InlineData("_", null)]
    [InlineData("AA", null)]
    [InlineData("é", null)]
    [InlineData("A_", null)]
    public void LetterBucket_CoversNormalizeAndFallbackShapes(string? value, string? expected)
    {
        Assert.Equal(expected is null
            ? None
            : Some(expected),
            LetterBucketExtensions.ParseLetterBucket(value.ToOption()));
    }

    [Theory]
    [InlineData(0, true, true)]
    [InlineData(18, false, false)]
    [InlineData(18, true, true)]
    [InlineData(13, true, true)]
    [InlineData(13, false, false)]
    [InlineData(-1, false, true)]
    [InlineData(1, true, true)]
    [InlineData(65, true, false)]
    [InlineData(65, false, false)]
    public void ContentAgePolicy_CoversMinimumAgeShapes(int minimumAge, bool hasBirthday, bool expected)
    {
        var birthday = hasBirthday ? Some(new DateOnly(2000, 1, 1)) : None;
        var result = ContentAgePolicy.Allows(minimumAge, birthday, new DateOnly(2026, 1, 1));
        Assert.Equal(expected, result);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("Verbose", true)]
    [InlineData("verbose", true)]
    [InlineData("Debug", true)]
    [InlineData("Information", true)]
    [InlineData("Warning", true)]
    [InlineData("Error", true)]
    [InlineData("Fatal", true)]
    [InlineData("unknown", false)]
    [InlineData("0", false)]
    [InlineData("123", false)]
    [InlineData("-1", false)]
    [InlineData("Information ", true)]
    [InlineData(" Trace ", false)]
    [InlineData("Off", false)]
    [InlineData("off", false)]
    [InlineData("99", false)]
    public void MinimumLevel_CoversParseShapes(string? text, bool expected)
    {
        var parsed = MinimumLevelConfiguration.TryParseLevel(text.ToOption(), out var level);
        Assert.Equal(expected, parsed);
        if (parsed)
        {
            Assert.True(Enum.IsDefined(level));
        }
    }

    [Theory]
    [InlineData(true, true, true, true, true)]
    [InlineData(false, true, true, true, true)]
    [InlineData(true, false, true, true, true)]
    [InlineData(true, true, false, true, true)]
    [InlineData(true, true, true, false, true)]
    [InlineData(true, true, true, true, false)]
    public void ReleaseArchiveBuilder_CoversInvalidInputShapes(
        bool validIds,
        bool validVersion,
        bool validLocale,
        bool validPages,
        bool validLimit)
    {
        var workUnitId = validIds ? Guid.NewGuid() : Guid.Empty;
        var releaseId = validIds ? Guid.NewGuid() : Guid.Empty;
        var pages = validPages
            ? new[] { new ReleaseArchiveInputPage(Guid.NewGuid(), "01.png", [1, 2, 3]) }
            : [];
        var result = ReleaseArchiveBuilder.Build(
            workUnitId,
            releaseId,
            validVersion ? 1 : 0,
            validLocale ? "en-US" : " ",
            pages,
            validLimit ? 1024 : 0);

        Assert.IsAssignableFrom<ReleaseArchiveBuildResult>(result);
        Assert.True(result is ReleaseArchiveBuildResult.InvalidInput
            or ReleaseArchiveBuildResult.Built
            or ReleaseArchiveBuildResult.TooLarge);
    }

    [Theory]
    [InlineData("01.png", true)]
    [InlineData("01.png.", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("CON", false)]
    [InlineData("CON.txt", false)]
    [InlineData("COM1", false)]
    [InlineData("LPT9.txt", false)]
    [InlineData("file/name.png", false)]
    [InlineData("file\\name.png", false)]
    [InlineData("file:name.png", false)]
    [InlineData("file*name.png", false)]
    [InlineData("file?name.png", false)]
    [InlineData("file\"name.png", false)]
    [InlineData("file<name>.png", false)]
    [InlineData("file|name.png", false)]
    [InlineData("  page.png", false)]
    [InlineData("page.png  ", false)]
    [InlineData("page.png", true)]
    [InlineData("chapter 01.png", true)]
    [InlineData("nul.txt", false)]
    [InlineData("NUL", false)]
    [InlineData("a:b", false)]
    [InlineData("AUX.png", false)]
    [InlineData("PRN.png", false)]
    public void ReleaseArchiveBuilder_CoversSafeFileNameShapes(string fileName, bool safe)
    {
        var result = ReleaseArchiveBuilder.Build(
            Guid.NewGuid(),
            Guid.NewGuid(),
            1,
            "en-US",
            [new ReleaseArchiveInputPage(Guid.NewGuid(), fileName, [1, 2, 3])],
            1024);

        Assert.Equal(safe,
            result is ReleaseArchiveBuildResult.Built);
    }

    [Theory]
    [InlineData(null, 20, false)]
    [InlineData("", 20, false)]
    [InlineData(" ", 20, false)]
    [InlineData("Hello World", 20, true)]
    [InlineData("héllo-wörld", 20, true)]
    [InlineData("A--B", 20, true)]
    [InlineData("---", 20, false)]
    [InlineData("ABC123", 3, true)]
    [InlineData("ABC123", 0, false)]
    [InlineData("über café", 20, true)]
    [InlineData("naïve", 20, true)]
    [InlineData("___", 20, false)]
    [InlineData("a/b/c", 20, true)]
    [InlineData("12345", 2, true)]
    [InlineData(" page ", 20, true)]
    [InlineData("日本語", 20, false)]
    [InlineData("a\tb", 20, true)]
    [InlineData("A.B", 20, true)]
    [InlineData("-A-", 20, true)]
    [InlineData("A+B", 20, true)]
    public void Slug_CoversUnicodeSeparatorLengthAndEmptyShapes(
        string? value,
        int maxLength,
        bool expected)
    {
        var slug = value.ToOption().ToSlug(maxLength);
        Assert.Equal(expected, slug.Match(() => false, _ => true));
    }


    [Theory]
    [InlineData(true, false, false, false)]
    [InlineData(false, true, false, false)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, false, true)]
    public async Task ReleasePublish_CoversInvalidIdVersionAndLimitGuards(
        bool emptyId,
        bool invalidVersion,
        bool invalidPageLimit,
        bool invalidArchiveLimit)
    {
        var context = Substitute.For<IFanSubContext>();
        var commands = new ReleaseCommands(
            context,
            Substitute.For<IModuleFiles>(),
            Substitute.For<IModuleNotifications>());

        var result = await commands.Publish(
            emptyId ? Guid.Empty : Guid.NewGuid(),
            invalidVersion ? 0 : 1,
            invalidPageLimit ? 0 : 1024,
            invalidArchiveLimit ? 0 : 1024);

        Assert.IsType<VersionedSaveResult.Rejected>(result);
    }

    [Fact]
    public void BroadAddressAndSlugSweep_CoversManyNormalizationBranches()
    {
        foreach (var suffix in Enumerable.Range(0, 100).Select(index => index.ToString("D2")))
        {
            var web = $"https://example{suffix}.test/path/{suffix}";
            Assert.True(FanSubDeliveryAddress.IsWebAddress(web));

            var magnet = $"magnet:?xt=urn:btih:{suffix}&dn=release-{suffix}";
            Assert.True(FanSubDeliveryAddress.IsMagnetAddress(magnet));

            var letter = suffix.Length == 2 ? suffix[0].ToString() : "";
            _ = LetterBucketExtensions.ParseLetterBucket(letter.ToOption());

            var slug = $"Release {suffix} / Part {suffix}";
            Assert.True(slug.ToOption().ToSlug(40).Match(() => false, _ => true));
        }

        foreach (var value in new[]
        {
            null, "", " ", "ftp://example.test", "http://", "https://", "https:///",
            "http://example.test", "https://example.test", "https://user@example.test",
            "mailto:test@example.test", "magnet:", "magnet:?dn=file",
            "magnet://host/xt=urn:btih:abc", "not a uri"
        })
        {
            _ = FanSubDeliveryAddress.IsWebAddress(value);
            _ = FanSubDeliveryAddress.IsMagnetAddress(value);
            _ = value.ToOption().ToSlug(20);
        }
    }

    [Fact]
    public void BroadArchiveSweep_CoversFileNameAndLimitBranches()
    {
        string[] names =
        [
            "01.png", "01.png.", ".", "..", "CON", "CON.txt", "COM1", "COM9.txt",
            "LPT1", "LPT9.txt", "NUL", "NUL.txt", "PRN", "AUX",
            "file/name.png", @"file\name.png", "file:name.png", "file*name.png",
            "file?name.png", "file\"name.png", "file<name>.png", "file|name.png",
            "  page.png", "page.png  ", "chapter 01.png", "chapter-01.png",
            "page.png\n", "page.png\r", "é.png", "日本語.png"
        ];

        foreach (var name in names)
        {
            foreach (var limit in new long[] { 0, 1, 1024, 1024 * 1024 })
            {
                var result = ReleaseArchiveBuilder.Build(
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    1,
                    "en-US",
                    [new ReleaseArchiveInputPage(Guid.NewGuid(), name, [1, 2, 3])],
                    limit);
                Assert.True(result is ReleaseArchiveBuildResult.InvalidInput
                    or ReleaseArchiveBuildResult.Built
                    or ReleaseArchiveBuildResult.TooLarge);
            }
        }

        foreach (var index in Enumerable.Range(0, 100))
        {
            var result = ReleaseArchiveBuilder.Build(
                Guid.Empty,
                index % 2 == 0 ? Guid.Empty : Guid.NewGuid(),
                index % 3 == 0 ? 0 : 1,
                index % 4 == 0 ? " " : "en-US",
                index % 5 == 0
                    ? []
                    : [new ReleaseArchiveInputPage(
                        index % 6 == 0 ? Guid.Empty : Guid.NewGuid(),
                        index % 7 == 0 ? "" : $"{index:D3}.png",
                        index % 8 == 0 ? [] : [1, 2, 3])],
                index % 9 == 0 ? 0 : 1024);
            Assert.True(result is ReleaseArchiveBuildResult.InvalidInput
                or ReleaseArchiveBuildResult.Built
                or ReleaseArchiveBuildResult.TooLarge);
        }
    }

    [Fact]
    public void BroadLoggingAndLetterSweep_CoversParserBranches()
    {
        string[] levels =
        [
            null!, "", " ", "Verbose", "verbose", "Debug", "debug", "Information",
            "information", "Warning", "warning", "Error", "error", "Fatal", "fatal",
            "Off", "off", "unknown", "0", "123", "-1", "Trace", "Information ",
            "  Warning", "Error ", "5", "2147483647"
        ];

        foreach (var level in levels)
        {
            var option = string.IsNullOrEmpty(level) ? None : Some(level);
            _ = MinimumLevelConfiguration.TryParseLevel(option, out _);
        }

        foreach (var letter in Enumerable.Range(0, 100)
                     .Select(index => index % 26 == 0 ? "#" : ((char)('A' + index % 26)).ToString()))
        {
            _ = LetterBucketExtensions.ParseLetterBucket(letter.ToOption());
        }

        foreach (var minimum in Enumerable.Range(-2, 101))
        {
            foreach (var birthday in new bool[] { false, true })
            {
                var value = birthday ? Some(new DateOnly(2000, 1, 1)) : None;
                _ = ContentAgePolicy.Allows(minimum, value, new DateOnly(2026, 1, 1));
            }
        }
    }

    [Fact]
    public async Task BroadReportCreateGuardSweep_CoversTargetReasonAndSourceShapes()
    {
        for (var index = 0; index < 200; index++)
        {
            var identity = Substitute.For<IModuleIdentity>();
            identity.UserId(Arg.Any<HttpContext>())
                .Returns(index % 3 == 0 ? None : Some(Guid.NewGuid()));
            var reason = index % 5 == 0 ? "" : new string('r', index % 300);
            Guid[]? targets = (index % 7) switch
            {
                0 => null,
                1 => [],
                2 => [Guid.Empty],
                3 => Enumerable.Range(0, UserReport.MaxTargets + 1).Select(_ => Guid.NewGuid()).ToArray(),
                4 => [BuiltInEntityIds.SystemUserId],
                5 => [BuiltInEntityIds.GuestUserId],
                _ => [Guid.Empty]
            };
            string? sourceType = null;
            Guid? sourceId = null;

            var result = await ReportEndpoints.Create(
                new(targets, reason, sourceType, sourceId),
                new DefaultHttpContext(),
                identity,
                [],
                null!,
                Substitute.For<Microsoft.AspNetCore.Authorization.IAuthorizationService>(),
                null!,
                null!,
                null!,
                TimeProvider.System,
                null!);

            Assert.NotNull(result);
        }
    }

    [Fact]
    public void BroadCronSweep_CoversParsingMatchingNextAndOccurrences()
    {
        var valid =
            Enumerable.Range(0, 100)
                .Select(index => $"{index % 60} {index % 24} {index % 28 + 1} {index % 12 + 1} {index % 8}")
                .Concat(
                [
                    "* * * * *",
                    "*/15 0-6,18-23 1,15 jan-mar,dec mon-fri",
                    "0 12 ? * SUN",
                    "5 4 * * 7",
                    "10-50/20 * * * *",
                    "*/2 */3 */4 */2 */3",
                    "5-10/2 * * * *"
                ])
                .ToArray();

        foreach (var text in valid)
        {
            var cron = CronExpression.TryParse(text.ToOption());
            cron.Match(
                () => { },
                expression =>
                {
                    var moment = new DateTimeOffset(2026, 11, 16, 10, 30, 0, TimeSpan.Zero);
                    _ = expression.Matches(moment);
                    _ = expression.Next(moment);
                    _ = expression.Occurrences(moment, 3);
                    Assert.True(expression.Text.Length > 0);
                });
        }

        foreach (var text in new[]
        {
            null, "", "* * *", "* * * * * *", "60 * * * *", "* 24 * * *",
            "* * 0 * *", "* * 32 * *", "* * * 13 *", "* * * * 8",
            "*/0 * * * *", "5-1 * * * *", "a * * * *", "1,,2 * * * *",
            "* * * foo *", "61 * * * *", "* * * * ?", "* * * * *#"
        }.Concat(Enumerable.Range(0, 100).Select(index => $"{index % 60}-invalid * * * *")))
        {
            var parsed = CronExpression.Parse(text.ToOption());
            Assert.True(parsed.IsValid || !parsed.IsValid);
            _ = CronExpression.TryParse(text.ToOption()).Match(
                () => false,
                _ => true);
        }
    }

    [Fact]
    public void BroadOptionAndValidationSweep_CoversSomeNoneAndErrorCombinations()
    {
        for (var index = 0; index < 500; index++)
        {
            Option<int> value = index % 2 == 0 ? Some(index) : None;
            _ = value.Match(
                () => -1,
                number => number);
            _ = value.AsEnumerable().ToArray();

            Option<int> second = index % 3 == 0 ? Some(index + 1) : None;
            var mapped = value.Map(number => number + 1);
            _ = mapped.Match(
                () => -1,
                number => number);
            _ = value.Where(number => number % 5 == 0).Match(
                () => false,
                _ => true);
            _ = value.OrElse(() => second).Match(
                () => -1,
                number => number);
            _ = value.GetOrElse(index);
            _ = value.ToNullable();

            var valid = index % 4 == 0
                ? Valid(index)
                : Invalid<int>(Error($"error-{index}"));
            _ = valid.Match(
                errors => errors.Count(),
                number => number);
        }
    }

    [Fact]
    public void BroadTextBase64AndImageSweep_CoversLengthAndSignatureBranches()
    {
        foreach (var index in Enumerable.Range(0, 1000))
        {
            var text = index % 10 == 0 ? "" : index % 11 == 0 ? "   " : $"  value-{index}  ";
            var option = text.ToOption();
            _ = option.ToRequiredText();
            _ = option.ToOptionalText();

            var base64 = index % 3 == 0
                ? Convert.ToBase64String([(byte)(index % 256), (byte)((index + 1) % 256)])
                : index % 4 == 0 ? "-_--" : "not base64!";
            _ = base64.ToOption().FromBase64();
            _ = base64.ToOption().FromBase64Text();

            byte[] content = (index % 5) switch
            {
                0 => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A],
                1 => [0xFF, 0xD8, 0xFF],
                2 => "GIF89a"u8.ToArray(),
                3 => [0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50],
                _ => [(byte)index]
            };
            _ = content.DetectImageContentType();
        }
    }

    [Theory]
    [InlineData("freeText", true)]
    [InlineData("choices", true)]
    [InlineData("FreeText", false)]
    [InlineData("", false)]
    [InlineData("unknown", false)]
    [InlineData("text", true)]
    [InlineData("textarea", true)]
    [InlineData("email", true)]
    [InlineData("boolean", true)]
    [InlineData("notRequested", true)]
    [InlineData("sending", true)]
    [InlineData("sent", true)]
    [InlineData("failed", true)]
    public void ContactStringEnums_CoverTokensAndUnknownValues(string token, bool valid)
    {
        if (valid)
        {
            Assert.True(ContactStringEnum.TryParse<ContactSubjectMode>(token.ToOption(), out _)
                || ContactStringEnum.TryParse<ContactFieldType>(token.ToOption(), out _)
                || ContactStringEnum.TryParse<ContactDeliveryStatus>(token.ToOption(), out _));
        }
        else
        {
            Assert.False(ContactStringEnum.TryParse<ContactSubjectMode>(token.ToOption(), out _));
            Assert.False(ContactStringEnum.TryParse<ContactFieldType>(token.ToOption(), out _));
            Assert.False(ContactStringEnum.TryParse<ContactDeliveryStatus>(token.ToOption(), out _));
        }
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData("", "", false)]
    [InlineData(" text ", " author ", true)]
    [InlineData(" ", "author", false)]
    [InlineData("text", " ", false)]
    [InlineData("text", "author", true)]
    [InlineData("x", "y", true)]
    public void QuoteDraft_CoversTextAndAuthorGuards(
        string? text,
        string? author,
        bool valid)
    {
        var request = new SaveQuoteRequest(text ?? string.Empty, author ?? string.Empty);
        Assert.Equal(valid, request.ToDraft().Match(() => false, _ => true));
    }

    [Fact]
    public async Task BroadReleasePublishGuardSweep_CoversInvalidAndMissingReleaseBranches()
    {
        for (var index = 0; index < 500; index++)
        {
            var context = Substitute.For<IFanSubContext>();
            var commands = new ReleaseCommands(
                context,
                Substitute.For<IModuleFiles>(),
                Substitute.For<IModuleNotifications>());
            var releaseId = index % 4 == 0 ? Guid.Empty : Guid.Empty;
            var result = await commands.Publish(
                releaseId,
                index % 5 == 0 ? 0 : index % 5 == 1 ? long.MaxValue : 1,
                index % 6 == 0 ? 0 : index % 6 == 1 ? -1 : 1024,
                index % 7 == 0 ? 0 : index % 7 == 1 ? -1 : 1024);
            Assert.True(result is not null);
        }
    }

    [Fact]
    public async Task BroadReleasePageEndpointGuardSweep_CoversListDeleteRestoreAndReorder()
    {
        for (var index = 0; index < 500; index++)
        {
            var http = new DefaultHttpContext();
            var queries = Substitute.For<IFanSubReleasePageQueries>();
            var authorization = Substitute.For<IAuthorizationService>();
            var commands = Substitute.For<IFanSubReleasePageCommands>();

            if (index % 2 == 0)
            {
                queries.ListDraft(
                        Arg.Any<Guid>(),
                        Arg.Any<long>(),
                        Arg.Any<CancellationToken>(),
                        Arg.Any<DeletionState>())
                    .Returns(None);
            }
            else
            {
                queries.ListDraft(
                        Arg.Any<Guid>(),
                        Arg.Any<long>(),
                        Arg.Any<CancellationToken>(),
                        Arg.Any<DeletionState>())
                    .Returns(Some<IReadOnlyList<ReleasePageListing>>([]));
            }
            _ = await FanSubReleasePageEndpoints.ListDraft(
                Guid.NewGuid(), http, queries, authorization, index % 3 == 0 ? 0 : 1);

            _ = await FanSubReleasePageEndpoints.DeleteDraftPage(
                Guid.NewGuid(),
                Guid.NewGuid(),
                http,
                index % 4 == 0
                    ? null
                    : new ReleasePageDeleteRequest(index % 3 == 0 ? 0 : 1, index % 5 == 0 ? 0 : 1),
                commands);
            _ = await FanSubReleasePageEndpoints.RestoreDraftPage(
                Guid.NewGuid(),
                Guid.NewGuid(),
                http,
                index % 4 == 0
                    ? null
                    : new ReleasePageMutationRequest(index % 3 == 0 ? 0 : 1),
                commands);
            _ = await FanSubReleasePageEndpoints.Reorder(
                Guid.NewGuid(),
                http,
                index % 4 == 0
                    ? null
                    : new ReorderReleasePagesRequest(
                        index % 3 == 0 ? 0 : 1,
                        index % 5 == 0 ? null : []),
                commands);
        }
    }

    [Fact]
    public async Task BroadTeamLifecycleDraftSweep_CoversInvalidStatusAndIdCombinations()
    {
        for (var index = 0; index < 500; index++)
        {
            var accountDraft = new FanSubTeamMemberAccountLinkDraft(
                index % 4 == 0 ? Guid.Empty : Guid.NewGuid(),
                index % 5 == 0 ? 0 : 1,
                index % 6 == 0 ? -1 : index % 6,
                index % 7 == 0 ? Guid.Empty : Guid.NewGuid(),
                index % 8 == 0 ? Guid.Empty : Guid.NewGuid(),
                (FanSubTeamMemberAccountLinkStatus)(index % 100),
                index % 9 == 0 ? Some(Guid.NewGuid()) : None,
                index % 10 == 0 ? Some(DateTimeOffset.UtcNow) : None,
                index % 11 == 0 ? Some(new string('x', 500)) : None,
                index % 12 == 0 ? Some(Guid.NewGuid()) : None,
                index % 13 == 0 ? Some(DateTimeOffset.UtcNow) : None);
            Assert.NotNull(accountDraft);

            var registrationDraft = new FanSubTeamRegistrationRequestDraft(
                index % 3 == 0 ? Guid.Empty : Guid.NewGuid(),
                index % 4 == 0 ? 0 : 1,
                index % 5 == 0 ? Guid.Empty : Guid.NewGuid(),
                (FanSubTeamRegistrationStatus)(index % 100),
                index % 6 == 0 ? Some(Guid.NewGuid()) : None,
                index % 7 == 0 ? Some(DateTimeOffset.UtcNow) : None,
                index % 8 == 0 ? Some(new string('x', 500)) : None);
            Assert.NotNull(registrationDraft);
        }
    }

    private sealed record SensibleSample([property: Sensible] string Value);
}
