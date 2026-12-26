using System.Text.Json;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi.Configuration;
using Behind.FanSub.WebApi.Endpoints;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubTeamLogoEndpointsTests
{
    [Fact]
    public async Task UploadStoresTheLogoAndPreservesTheCurrentProfile()
    {
        var id = Guid.NewGuid();
        var currentLogoId = Guid.NewGuid();
        var logoId = Guid.NewGuid();
        var content = TestImages.Png(16, 16);
        var team = Team(id, currentLogoId);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindTeam(id, Arg.Any<CancellationToken>()).Returns(Some(team));
        var files = Substitute.For<IModuleFiles>();
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>()).Returns(logoId);
        var commands = Substitute.For<IVersionedCommands<FanSubTeamDraft>>();
        commands.Update(id, 4, Arg.Any<FanSubTeamDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(id, 5)));
        var httpContext = RequestWith(content);

        var result = Assert.IsType<Created<FanSubTeamLogoUploadResponse>>(
            await FanSubTeamLogoEndpoints.Upload(
                id, httpContext, 4, "logo.png", queries, commands, files, Configuration()));

        var response = result.Value!;
        Assert.Equal(201, result.StatusCode);
        Assert.Equal($"/fansub/manage/teams/{id}/logos/{logoId}", result.Location);
        Assert.Equal(id, response.Id);
        Assert.Equal(5, response.Version);
        Assert.Equal(logoId, response.LogoId);
        Assert.True(JsonSchemas.IsValid("fansub-team-logos-api-1.0.0",
            JsonSerializer.SerializeToNode(response, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        Assert.Equal("no-store", httpContext.Response.Headers.CacheControl);
        await files.Received(1).Add(
            Arg.Is<IModuleFiles.Upload>(upload =>
                upload.Type == FanSubFileTypes.TeamLogos
                && upload.FileName == "logo.png"
                && upload.ContentType == "image/png"
                && upload.Content.SequenceEqual(content)),
            httpContext.RequestAborted);
        await files.DidNotReceive().Attach(
            Arg.Any<string>(),
            Arg.Any<Guid>(),
            Arg.Any<IReadOnlyCollection<Guid>>(),
            Arg.Any<CancellationToken>());
        await commands.Received(1).Update(
            id,
            4,
            Arg.Is<FanSubTeamDraft>(draft =>
                draft.FullName == team.FullName
                && draft.ShortCode == team.ShortCode
                && draft.Members.SequenceEqual(team.Members)
                && draft.WebsiteUrl == team.WebsiteUrl
                && draft.Description == team.Description
                && draft.LogoId == Some(logoId)),
            httpContext.RequestAborted);
    }

    [Fact]
    public async Task RejectedUploadRemovesTheUnscopedVfsFile()
    {
        var id = Guid.NewGuid();
        var logoId = Guid.NewGuid();
        var content = TestImages.Png(16, 16);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindTeam(id, Arg.Any<CancellationToken>()).Returns(Some(Team(id, null)));
        var files = Substitute.For<IModuleFiles>();
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>()).Returns(logoId);
        files.DeleteUnscopedFile(FanSubFileTypes.TeamLogos, logoId, CancellationToken.None).Returns(true);
        var commands = Substitute.For<IVersionedCommands<FanSubTeamDraft>>();
        commands.Update(id, 4, Arg.Any<FanSubTeamDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());

        var result = await FanSubTeamLogoEndpoints.Upload(
            id, RequestWith(content), 4, "logo.png", queries, commands, files, Configuration());

        Assert.IsType<Conflict<VersionedConflictResponse>>(result);
        await files.Received(1).DeleteUnscopedFile(
            FanSubFileTypes.TeamLogos, logoId, CancellationToken.None);
    }

    [Fact]
    public async Task UploadExceptionStillCleansUpTheUnscopedVfsFile()
    {
        var id = Guid.NewGuid();
        var logoId = Guid.NewGuid();
        var content = TestImages.Png(16, 16);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindTeam(id, Arg.Any<CancellationToken>()).Returns(Some(Team(id, null)));
        var files = Substitute.For<IModuleFiles>();
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>()).Returns(logoId);
        files.DeleteUnscopedFile(FanSubFileTypes.TeamLogos, logoId, CancellationToken.None).Returns(true);
        var commands = Substitute.For<IVersionedCommands<FanSubTeamDraft>>();
        commands.Update(id, 4, Arg.Any<FanSubTeamDraft>(), Arg.Any<CancellationToken>())
            .Returns<Task<VersionedSaveResult>>(_ => throw new InvalidOperationException("update failed"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => FanSubTeamLogoEndpoints.Upload(
            id, RequestWith(content), 4, "logo.png", queries, commands, files, Configuration()));
        await files.Received(1).DeleteUnscopedFile(
            FanSubFileTypes.TeamLogos, logoId, CancellationToken.None);
    }

    [Fact]
    public async Task UploadToleratesOwnerDeletionWinningTheCleanupRace()
    {
        var id = Guid.NewGuid();
        var logoId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindTeam(id, Arg.Any<CancellationToken>()).Returns(Some(Team(id, null)));
        var files = Substitute.For<IModuleFiles>();
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>()).Returns(logoId);
        files.DeleteUnscopedFile(FanSubFileTypes.TeamLogos, logoId, CancellationToken.None).Returns(false);
        files.Exists(FanSubFileTypes.TeamLogos, logoId, Arg.Any<CancellationToken>()).Returns(false);
        var commands = Substitute.For<IVersionedCommands<FanSubTeamDraft>>();
        commands.Update(id, 4, Arg.Any<FanSubTeamDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.NotFound());

        var result = await FanSubTeamLogoEndpoints.Upload(
            id, RequestWith(TestImages.Png(16, 16)), 4, "logo.png", queries, commands, files, Configuration());

        Assert.IsType<NotFound>(result);
        await files.Received(1).DeleteUnscopedFile(
            FanSubFileTypes.TeamLogos, logoId, CancellationToken.None);
    }

    [Fact]
    public async Task UploadChecksVersionSizeAndImageContentBeforeStoring()
    {
        var id = Guid.NewGuid();
        var team = Team(id, null);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindTeam(id, Arg.Any<CancellationToken>()).Returns(Some(team));
        var files = Substitute.For<IModuleFiles>();
        var commands = Substitute.For<IVersionedCommands<FanSubTeamDraft>>();

        var stale = await FanSubTeamLogoEndpoints.Upload(
            id, RequestWith(TestImages.Png(4, 4)), 3, "logo.png", queries, commands, files, Configuration());
        Assert.IsType<Conflict<VersionedConflictResponse>>(stale);
        await files.DidNotReceive().Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>());

        var tooLargeContext = RequestWith(TestImages.Png(4, 4));
        var tooLarge = Assert.IsType<JsonHttpResult<FanSubTeamLogoLimitResponse>>(
            await FanSubTeamLogoEndpoints.Upload(
                id, tooLargeContext, 4, "logo.png", queries, commands, files, Configuration(1)));
        Assert.Equal(StatusCodes.Status413PayloadTooLarge, tooLarge.StatusCode);
        Assert.Equal(1, tooLarge.Value!.MaxBytes);
        Assert.True(JsonSchemas.IsValid("fansub-team-logos-api-1.0.0",
            JsonSerializer.SerializeToNode(tooLarge.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));

        var unsupported = await FanSubTeamLogoEndpoints.Upload(
            id, RequestWith([1, 2, 3]), 4, "logo.png", queries, commands, files, Configuration());
        Assert.Equal(
            StatusCodes.Status415UnsupportedMediaType,
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(unsupported).StatusCode);
        await files.DidNotReceive().Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UploadMissingOwnerAndEmptyBodyAreRejectedBeforeStorage()
    {
        var id = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindTeam(id, Arg.Any<CancellationToken>())
            .Returns(None);
        var files = Substitute.For<IModuleFiles>();

        Assert.IsType<NotFound>(await FanSubTeamLogoEndpoints.Upload(
            id,
            RequestWith(TestImages.Png(4, 4)),
            1,
            "logo.png",
            queries,
            Substitute.For<IVersionedCommands<FanSubTeamDraft>>(),
            files,
            Configuration()));

        queries.FindTeam(id, Arg.Any<CancellationToken>())
            .Returns(Some(Team(id, null)));
        var empty = RequestWith([]);
        Assert.Equal(
            StatusCodes.Status400BadRequest,
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(
                await FanSubTeamLogoEndpoints.Upload(
                    id,
                    empty,
                    4,
                    "logo.png",
                    queries,
                    Substitute.For<IVersionedCommands<FanSubTeamDraft>>(),
                    files,
                    Configuration())).StatusCode);
        await files.DidNotReceive().Add(
            Arg.Any<IModuleFiles.Upload>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UploadEnforcesStreamLimitAndRejectsAnEmptyStoredId()
    {
        var id = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindTeam(id, Arg.Any<CancellationToken>()).Returns(Some(Team(id, null)));
        var files = Substitute.For<IModuleFiles>();
        var commands = Substitute.For<IVersionedCommands<FanSubTeamDraft>>();
        Assert.IsType<BadRequest>(await FanSubTeamLogoEndpoints.Upload(
            id, RequestWith([]), 0, null, queries, commands, files, Configuration()));

        var feature = Substitute.For<IHttpMaxRequestBodySizeFeature>();
        var oversized = RequestWith([1, 2, 3, 4, 5]);
        oversized.Request.ContentLength = null;
        oversized.Features.Set(feature);
        var limit = await FanSubTeamLogoEndpoints.Upload(
            id, oversized, 4, null, queries, commands, files, Configuration(4));
        Assert.Equal(413, Assert.IsAssignableFrom<IStatusCodeHttpResult>(limit).StatusCode);
        Assert.Equal(4, feature.MaxRequestBodySize);
        await files.DidNotReceiveWithAnyArgs().Add(default!, default);

        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>()).Returns(Guid.Empty);
        await Assert.ThrowsAsync<InvalidOperationException>(() => FanSubTeamLogoEndpoints.Upload(
            id, RequestWith(TestImages.Png(4, 4)), 4, null, queries, commands, files, Configuration()));
        await commands.DidNotReceiveWithAnyArgs().Update(default, default, default!, default);
    }

    [Fact]
    public async Task RemoveClearsOnlyTheLogoAndReturnsTheNewVersion()
    {
        var id = Guid.NewGuid();
        var team = Team(id, Guid.NewGuid());
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindTeam(id, Arg.Any<CancellationToken>()).Returns(Some(team));
        var commands = Substitute.For<IVersionedCommands<FanSubTeamDraft>>();
        commands.Update(id, 4, Arg.Any<FanSubTeamDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(id, 5)));

        var context = new DefaultHttpContext();
        var result = Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(
            await FanSubTeamLogoEndpoints.Remove(id, context, 4, queries, commands));

        Assert.Equal(new VersionedSavedResponse(id, 5), result.Value);
        Assert.True(JsonSchemas.IsValid("fansub-team-logos-api-1.0.0",
            JsonSerializer.SerializeToNode(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        await commands.Received(1).Update(
            id,
            4,
            Arg.Is<FanSubTeamDraft>(draft =>
                draft.FullName == team.FullName
                && draft.ShortCode == team.ShortCode
                && draft.Members.SequenceEqual(team.Members)
                && draft.WebsiteUrl == team.WebsiteUrl
                && draft.Description == team.Description
                && draft.LogoId.IsNone()),
            context.RequestAborted);
    }

    [Fact]
    public async Task RemoveRequiresCurrentTeamLogoAndVersion()
    {
        var id = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var commands = Substitute.For<IVersionedCommands<FanSubTeamDraft>>();
        var http = new DefaultHttpContext();
        Assert.IsType<BadRequest>(await FanSubTeamLogoEndpoints.Remove(id, http, 0, queries, commands));
        Assert.IsType<NotFound>(await FanSubTeamLogoEndpoints.Remove(id, http, 4, queries, commands));
        queries.FindTeam(id, http.RequestAborted).Returns(Some(Team(id, null)));
        Assert.IsType<NotFound>(await FanSubTeamLogoEndpoints.Remove(id, http, 4, queries, commands));
        queries.FindTeam(id, http.RequestAborted).Returns(Some(Team(id, Guid.NewGuid())));
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubTeamLogoEndpoints.Remove(id, http, 3, queries, commands)).StatusCode);
        await commands.DidNotReceiveWithAnyArgs().Update(default, default, default!, default);
    }

    [Fact]
    public async Task ManagementLogoServesOnlyTheCurrentScopedImage()
    {
        var id = Guid.NewGuid();
        var logoId = Guid.NewGuid();
        var image = TestImages.Png(16, 16);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindTeam(id, Arg.Any<CancellationToken>()).Returns(Some(Team(id, logoId)));
        var files = Substitute.For<IModuleFiles>();
        files.OpenScoped(FanSubFileTypes.TeamLogos, id, logoId, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileContent("image/png", image)));
        var context = new DefaultHttpContext();

        var result = Assert.IsType<FileContentHttpResult>(
            await FanSubTeamLogoEndpoints.ManagementLogo(
                id, logoId, context, queries, files, Configuration()));

        Assert.Equal("image/png", result.ContentType);
        Assert.Equal(image, result.FileContents);
        Assert.Equal("no-store", context.Response.Headers.CacheControl);

        var stale = await FanSubTeamLogoEndpoints.ManagementLogo(
            id, Guid.NewGuid(), new DefaultHttpContext(), queries, files, Configuration());
        Assert.IsType<NotFound>(stale);
        await files.DidNotReceive().OpenScoped(
            FanSubFileTypes.TeamLogos,
            id,
            Arg.Is<Guid>(key => key != logoId),
            Arg.Any<int>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PublicLogoRequiresPublicTeamVisibility()
    {
        var id = Guid.NewGuid();
        var logoId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindTeam(id, Arg.Any<CancellationToken>()).Returns(Some(Team(id, logoId)));
        var files = Substitute.For<IModuleFiles>();

        Assert.IsType<NotFound>(await FanSubPublicTeamEndpoints.Logo(
            id, logoId, new DefaultHttpContext(), queries, files, Configuration()));
        await files.DidNotReceive().OpenScoped(
            Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PublicLogoServesOnlyTheCurrentScopedImageForAVisibleTeam()
    {
        var id = Guid.NewGuid();
        var logoId = Guid.NewGuid();
        var image = TestImages.Png(16, 16);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindPublicTeam(id, Arg.Any<CancellationToken>()).Returns(Some(Team(id, logoId)));
        var files = Substitute.For<IModuleFiles>();
        files.OpenScoped(FanSubFileTypes.TeamLogos, id, logoId, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileContent("image/png", image)));
        var context = new DefaultHttpContext();

        var result = Assert.IsType<FileContentHttpResult>(
            await FanSubPublicTeamEndpoints.Logo(id, logoId, context, queries, files, Configuration()));

        Assert.Equal("image/png", result.ContentType);
        Assert.Equal(image, result.FileContents);
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        await files.Received(1).OpenScoped(
            FanSubFileTypes.TeamLogos,
            id,
            logoId,
            Arg.Any<int>(),
            context.RequestAborted);

        var stale = await FanSubPublicTeamEndpoints.Logo(
            id, Guid.NewGuid(), new DefaultHttpContext(), queries, files, Configuration());
        Assert.IsType<NotFound>(stale);
        await files.DidNotReceive().OpenScoped(
            FanSubFileTypes.TeamLogos,
            id,
            Arg.Is<Guid>(key => key != logoId),
            Arg.Any<int>(),
            Arg.Any<CancellationToken>());
    }

    private static FanSubTeamListing Team(Guid id, Guid? logoId) =>
        new(
            id,
            4,
            "Example",
            "EXAMPLE",
            ["Alice", "Bob"],
            Some("https://example.org"),
            "A translation team.",
            logoId is { } current ? Some(current) : None,
            false);

    private static DefaultHttpContext RequestWith(byte[] content)
    {
        var context = new DefaultHttpContext();
        context.Request.Body = new MemoryStream(content);
        context.Request.ContentLength = content.Length;
        return context;
    }

    private static IOptionsSnapshot<FanSubConfiguration> Configuration(long maxBytes = FanSubConfiguration.DefaultMaxPageImageBytes)
    {
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        options.Value.Returns(new FanSubConfiguration { MaxPageImageBytes = maxBytes });
        return options;
    }
}
