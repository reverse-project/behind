using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.FanSub.Database;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Database.Sqlite;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi.Configuration;
using Behind.FanSub.WebApi.Endpoints;
using Behind.Tests.Helpers;
using Behind.Web.Database.Sqlite;
using Behind.Web.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.Text.Json;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubPublicCatalogEndpointsTests
{
    [Fact]
    public async Task FilterChoicesExposeStableTeamIdentifiers()
    {
        var id = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.ListPublicCatalogFilterChoices(Arg.Any<CancellationToken>())
            .Returns(new PublicCatalogFilterChoices(["Team"], ["Fantasy"], [new PublicWorkTeam(id, "Team", "T")]));
        var context = new DefaultHttpContext();

        var response = Assert.IsType<JsonHttpResult<PublicCatalogFilterChoicesResponse>>(
            await FanSubPublicTeamEndpoints.FilterChoices(context, queries));

        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        Assert.Equal(new PublicCatalogTeamResponse(id, "Team", "T"), Assert.Single(response.Value!.TeamItems));
        Assert.Equal(["Team"], response.Value.Teams);
    }

    [Fact]
    public async Task PublicTeamProfileReturnsMembersAndPublishedStatistics()
    {
        var id = Guid.NewGuid();
        var logoId = Guid.NewGuid();
        var team = new FanSubTeamListing(
            id, 3, "Example Team", "ET", ["Alice", "Bob"], Some("https://example.org"),
            "A team description.", Some(logoId), false,
            MemberStatuses: [FanSubTeamMemberStatus.Active, FanSubTeamMemberStatus.Inactive]);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindPublicTeam(id, Arg.Any<CancellationToken>()).Returns(Some(team));
        var accountId = Guid.NewGuid();
        var memberLinks = Substitute.For<IFanSubTeamMemberAccountLinkQueries>();
        memberLinks.ListCurrentTeamMemberAccountLinks(id, team.Version, Arg.Any<CancellationToken>())
            .Returns([new CurrentTeamMemberAccountLink(accountId, 0)]);
        queries.ListPublicTeamStatistics(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([new PublicTeamStatistics(id, 4, 2, ["en-US", "hu-HU"])]);
        var context = new DefaultHttpContext();

        var response = Assert.IsType<JsonHttpResult<PublicTeamProfileResponse>>(
            await FanSubPublicTeamEndpoints.Find(id, context, queries, memberLinks));

        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        Assert.Equal(id, response.Value!.Id);
        Assert.Equal(team.Members[0], response.Value.Members[0].Name);
        Assert.Equal("Active", response.Value.Members[0].Status);
        Assert.Equal($"#/user/{accountId}", response.Value.Members[0].ProfileUrl);
        Assert.Equal(team.Members[1], response.Value.Members[1].Name);
        Assert.Equal("Inactive", response.Value.Members[1].Status);
        Assert.Null(response.Value.Members[1].ProfileUrl);
        Assert.Equal(team.Description, response.Value.Description);
        Assert.Equal($"/fansub/catalog/teams/{id}/logos/{logoId}", response.Value.LogoImageUrl);
        Assert.Equal(4, response.Value.ReleaseCount);
        Assert.Equal(2, response.Value.WorkCount);
        Assert.True(JsonSchemas.IsValid("fansub-team-profile-api-1.0.0",
            JsonSerializer.SerializeToNode(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        await memberLinks.Received(1).ListCurrentTeamMemberAccountLinks(id, team.Version, context.RequestAborted);
        await queries.Received(1).ListPublicTeamStatistics(
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { id })), context.RequestAborted);
    }

    [Fact]
    public void TeamStatusRequestsDeserializeFromJson()
    {
        const string json = """
            {"fullName":"Team","shortCode":"T","members":[{"name":"Alice","status":"Inactive"}],
             "websiteUrl":null,"description":"Description","logoId":null,"expectedVersion":1}
            """;
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.Equal(JsonValueKind.Array, Assert.IsType<JsonElement>(
            JsonSerializer.Deserialize<FanSubTeamRequest>(json, options)!.Members).ValueKind);
        Assert.Equal(JsonValueKind.Array, Assert.IsType<JsonElement>(
            JsonSerializer.Deserialize<UpdateFanSubTeamRequest>(json, options)!.Members).ValueKind);
        Assert.Equal(JsonValueKind.Array, Assert.IsType<JsonElement>(
            JsonSerializer.Deserialize<SubmitTeamRegistrationRequest>(json, options)!.Members).ValueKind);
    }

    [Fact]
    public async Task PublicTeamProfileIsNotFoundWhenTheTeamIsNotPublic()
    {
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var memberLinks = Substitute.For<IFanSubTeamMemberAccountLinkQueries>();
        var context = new DefaultHttpContext();

        Assert.IsType<NotFound>(await FanSubPublicTeamEndpoints.Find(Guid.NewGuid(), context, queries, memberLinks));
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        await memberLinks.DidNotReceive().ListCurrentTeamMemberAccountLinks(
            Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>());
        await queries.DidNotReceive().ListPublicTeamStatistics(
            Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task PublicReleasesRequireVisiblePropertyAndExposePublishedFields()
    {
        var id = Guid.NewGuid();
        var releaseId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var context = new DefaultHttpContext();
        Assert.IsType<NotFound>(await FanSubPublicCatalogEndpoints.ListPublicReleases(id, context, queries));
        await queries.DidNotReceive().ListPublicReleases(id, Arg.Any<Flipper>(), Arg.Any<CancellationToken>());
        queries.FindPublicIntellectualProperty(id, Arg.Any<CancellationToken>())
            .Returns(Some(new IntellectualPropertyListing(id, 1, "IP", "", null, false)));
        queries.ListPublicReleases(id, Arg.Any<Flipper>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReleaseListing>(1, 2, 1, 100,
                Some<IEnumerable<ReleaseListing>>([new ReleaseListing(
                    releaseId, 4, Guid.NewGuid(), "Chapter", Guid.NewGuid(), "Work",
                    id, "IP", "hu-HU", ReleaseStatus.Published, "Description", false)])));

        var result = Assert.IsType<JsonHttpResult<PublicCatalogReleasesResponse>>(
            await FanSubPublicCatalogEndpoints.ListPublicReleases(id, context, queries, 2, 1000));
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        Assert.Equal(new PublicCatalogReleaseResponse(releaseId, "Work", "Chapter", "hu-HU"),
            Assert.Single(result.Value!.Items.Items));
        Assert.True(JsonSchemas.IsValid("fansub-catalog-releases-api-1.0.0",
            JsonSerializer.SerializeToNode(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        await queries.Received(1).ListPublicReleases(id,
            Arg.Is<Flipper>(page => page.Index == 2 && page.Size == 100), context.RequestAborted);
    }

    [Fact]
    public async Task PublicReleaseFilterForwardsTheSelectedTeam()
    {
        var id = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindPublicIntellectualProperty(id, Arg.Any<CancellationToken>())
            .Returns(Some(new IntellectualPropertyListing(id, 1, "IP", "", null, false)));
        queries.ListPublicReleases(id, Arg.Any<Flipper>(), Arg.Any<CancellationToken>(), Some(teamId))
            .Returns(new PagedResult<ReleaseListing>(0, 1, 0, 10, None));
        var context = new DefaultHttpContext();

        Assert.IsType<JsonHttpResult<PublicCatalogReleasesResponse>>(
            await FanSubPublicCatalogEndpoints.ListPublicReleases(id, context, queries, teamId: teamId));
        await queries.Received(1).ListPublicReleases(
            id, Arg.Any<Flipper>(), context.RequestAborted, Some(teamId));
    }

    [Fact]
    public async Task PublicIndexNormalizesSearchAndReturnsOnlyPublicFields()
    {
        var id = Guid.NewGuid();
        var coverImageId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.ListPublicIntellectualProperties(Arg.Any<ListRequest>(), Arg.Any<CancellationToken>(), Arg.Any<PublicCatalogFilters>())
            .Returns(new PagedResult<IntellectualPropertyListing>(
                1, 2, 1, 100,
                Some<IEnumerable<IntellectualPropertyListing>>(
                    [new IntellectualPropertyListing(
                        id, 4, "Example", "Description", Guid.NewGuid(), false, coverImageId)])));
        queries.ListPublicCatalogCardData(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns([new PublicCatalogCardData(id, ["hu-HU"], [new PublicWorkTeam(teamId, "Team", "TM")])]);
        var context = new DefaultHttpContext();

        var response = Assert.IsType<JsonHttpResult<PublicCatalogResponse>>(
            await FanSubPublicCatalogEndpoints.ListPublicIntellectualProperties(context, queries, 2, 1000, "  Example  "));

        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        var item = Assert.Single(response.Value!.Items.Items);
        Assert.Equal(
            $"/fansub/catalog/intellectual-properties/{id}/cover-images/{coverImageId}",
            item.CoverImageUrl);
        Assert.Equal(["hu-HU"], item.Languages);
        Assert.Equal(new PublicCatalogTeamResponse(teamId, "Team", "TM"), Assert.Single(item.Teams));
        await queries.Received(1).ListPublicCatalogCardData(
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { id })), context.RequestAborted);
        Assert.True(JsonSchemas.IsValid("fansub-catalog-index-api-1.0.0",
            JsonSerializer.SerializeToNode(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
        await queries.Received(1).ListPublicIntellectualProperties(
            Arg.Is<ListRequest>(request => request.Flipper.Index == 2 && request.Flipper.Size == 100
                                           && request.Search == Some("Example")),
            context.RequestAborted);
    }

    [Fact]
    public async Task PublicIndexNormalizesAndCombinesFilters()
    {
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var teamId = Guid.NewGuid();
        queries.ListPublicIntellectualProperties(
                Arg.Any<ListRequest>(), Arg.Any<CancellationToken>(), Arg.Any<PublicCatalogFilters>())
            .Returns(new PagedResult<IntellectualPropertyListing>(0, 1, 0, 10, None));
        var context = new DefaultHttpContext();

        Assert.IsType<JsonHttpResult<PublicCatalogResponse>>(
            await FanSubPublicCatalogEndpoints.ListPublicIntellectualProperties(
                context, queries, search: " Name ", team: " Team ", genre: " Genre ",
                kind: " manga ", status: " CLOSED ", teamId: teamId));

        await queries.Received(1).ListPublicIntellectualProperties(
            Arg.Is<ListRequest>(request => request.Search == Some("Name")),
            context.RequestAborted,
            Arg.Is<PublicCatalogFilters>(filters => filters.Team == Some("Team")
                && filters.Genre == Some("Genre") && filters.Kind == Some(WorkKind.Manga)
                && filters.Status == Some(WorkStatus.Closed) && filters.TeamId == Some(teamId)));
        await queries.Received(1).ListPublicCatalogCardData(
            Arg.Any<IReadOnlyCollection<Guid>>(), context.RequestAborted, Some(teamId));
    }

    [Theory]
    [InlineData("Unknown", null, "kind")]
    [InlineData("0", null, "kind")]
    [InlineData("Manga, AnimeSeries", null, "kind")]
    [InlineData(null, "Unknown", "status")]
    [InlineData(null, "0", "status")]
    [InlineData(null, "Active, Closed", "status")]
    public async Task PublicIndexRejectsInvalidEnumNames(string? kind, string? status, string field)
    {
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var context = new DefaultHttpContext();
        var result = Assert.IsType<ProblemHttpResult>(
            await FanSubPublicCatalogEndpoints.ListPublicIntellectualProperties(
                context, queries, kind: kind, status: status));

        Assert.Equal(400, result.StatusCode);
        Assert.Contains(field, Assert.IsType<HttpValidationProblemDetails>(result.ProblemDetails).Errors.Keys);
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        await queries.DidNotReceive().ListPublicIntellectualProperties(
            Arg.Any<ListRequest>(), Arg.Any<CancellationToken>(), Arg.Any<PublicCatalogFilters>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublicIndexRejectsOverlongTextFilters(bool team)
    {
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var term = new string('x', 201);
        var result = Assert.IsType<ProblemHttpResult>(
            await FanSubPublicCatalogEndpoints.ListPublicIntellectualProperties(
                new DefaultHttpContext(), queries, team: team ? term : null, genre: team ? null : term));

        Assert.Equal(400, result.StatusCode);
        await queries.DidNotReceive().ListPublicIntellectualProperties(
            Arg.Any<ListRequest>(), Arg.Any<CancellationToken>(), Arg.Any<PublicCatalogFilters>());
    }

    [Fact]
    public async Task PublicIndexTreatsBlankFiltersAsAbsent()
    {
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.ListPublicIntellectualProperties(
                Arg.Any<ListRequest>(), Arg.Any<CancellationToken>(), Arg.Any<PublicCatalogFilters>())
            .Returns(new PagedResult<IntellectualPropertyListing>(0, 1, 0, 10, None));
        var context = new DefaultHttpContext();

        Assert.IsType<JsonHttpResult<PublicCatalogResponse>>(
            await FanSubPublicCatalogEndpoints.ListPublicIntellectualProperties(
                context, queries, team: " ", genre: " ", kind: " ", status: " "));

        await queries.Received(1).ListPublicIntellectualProperties(
            Arg.Any<ListRequest>(), context.RequestAborted, default);
    }

    [Fact]
    public async Task PublicPropertyIncludesCatalogDetailsAndSafeNavigationLinks()
    {
        var id = Guid.NewGuid();
        var relatedPropertyId = Guid.NewGuid();
        var releaseId = Guid.NewGuid();
        var groupId = Guid.NewGuid();
        var chapterId = Guid.NewGuid();
        var looseChapterId = Guid.NewGuid();
        var workId = Guid.NewGuid();
        var workCoverId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindPublicIntellectualPropertyCatalog(id, Arg.Any<CancellationToken>())
            .Returns(Some(new PublicIntellectualPropertyCatalogListing(
                new IntellectualPropertyListing(id, 4, "Example", "Description", null, false),
                ["Example alias"],
                ["Adventure"],
                [
                    new PublicCatalogWorkListing(
                        "Example manga",
                        "Work description",
                        WorkKind.AnimeSeries,
                        ["Manga alias"],
                        ["Adventure", "Mystery"],
                        [
                            new PublicCatalogWorkRelationshipListing(
                                relatedPropertyId,
                                "Related work",
                                WorkRelationshipKind.Sequel)
                        ],
                        [
                            new PublicCatalogWorkUnitListing(
                                chapterId,
                                "Chapter 1",
                                1,
                                [new PublicCatalogReleaseListing(Guid.NewGuid(), releaseId, "hu-HU")],
                                groupId,
                                IsFiller: true),
                            new PublicCatalogWorkUnitListing(looseChapterId, "Loose chapter", 2, [])
                        ],
                        [new PublicCatalogWorkGroupListing(groupId, "Volume 1", 1)],
                        Id: workId,
                        CoverImageId: workCoverId)
                ])));

        var context = new DefaultHttpContext();
        var result = Assert.IsType<JsonHttpResult<PublicIntellectualPropertyResponse>>(
            await FanSubPublicCatalogEndpoints.FindPublicIntellectualProperty(
                id,
                context,
                queries,
                Substitute.For<IModuleFiles>(),
                Configuration()));
        var property = result.Value!;
        var work = Assert.Single(property.Works);

        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        Assert.Equal(["Example alias"], property.Aliases);
        Assert.Equal(["Adventure"], property.Genres);
        Assert.Equal("AnimeSeries", work.Kind);
        Assert.Equal(workId, work.Id);
        Assert.Equal($"/fansub/catalog/intellectual-properties/{id}/works/{workId}/cover-images/{workCoverId}",
            work.CoverImageUrl);
        Assert.Equal(["Manga alias"], work.Aliases);
        Assert.Equal(["Adventure", "Mystery"], work.Genres);
        Assert.Equal(
            $"#/fansub/catalog/{relatedPropertyId}",
            Assert.Single(work.Relationships).Href);
        Assert.Equal(
            $"#/fansub/reader/{releaseId}",
            Assert.Single(work.Units[0].Releases).Href);
        Assert.Equal("Chapter 1", Assert.Single(Assert.Single(work.Groups).Units).Name);
        Assert.True(work.Units[0].IsFiller);
        Assert.True(Assert.Single(Assert.Single(work.Groups).Units).IsFiller);
        Assert.False(Assert.Single(work.UngroupedUnits).IsFiller);
        Assert.Equal("Loose chapter", Assert.Single(work.UngroupedUnits).Name);
        Assert.Equal(chapterId, Assert.Single(Assert.Single(work.Groups).Units).Id);
        Assert.Equal(looseChapterId, Assert.Single(work.UngroupedUnits).Id);
        Assert.Equal([chapterId, looseChapterId], work.Units.Select(unit => unit.Id));
        Assert.Equal(2, work.Units.Count);
        Assert.True(JsonSchemas.IsValid("fansub-catalog-index-api-1.0.0",
            JsonSerializer.SerializeToNode(property, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
    }

    [Fact]
    public async Task UploadHeaderImageStoresAndVersionsAValidatedImage()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var database = new FanSubContextSqlite(
            new DbContextOptionsBuilder<FanSubContextSqlite>().UseSqlite(connection).Options);
        var context = Substitute.For<IFanSubContext>();
        context.Context.Returns(database);
        var id = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var coverImageId = Guid.NewGuid();
        var content = TestImages.Png(16, 16);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindIntellectualProperty(id, Arg.Any<CancellationToken>())
            .Returns(Some(new IntellectualPropertyListing(
                id, 3, "Example", "Description", null, false, coverImageId)));
        var files = Substitute.For<IModuleFiles>();
        files.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Assert.NotNull(database.Database.CurrentTransaction);
                return Task.FromResult(imageId);
            });
        files.Attach(
                FanSubFileTypes.IntellectualPropertyHeaderImages,
                id,
                Arg.Any<IReadOnlyCollection<Guid>>(),
                Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Assert.NotNull(database.Database.CurrentTransaction);
                return Task.CompletedTask;
            });
        files.GetScoped(
                FanSubFileTypes.IntellectualPropertyHeaderImages,
                id,
                imageId,
                Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Assert.NotNull(database.Database.CurrentTransaction);
                return Task.FromResult(Some(new IModuleFiles.FileMetadata(
                    imageId,
                    1,
                    "header.png",
                    "image/png",
                    content.Length)));
            });
        var commands = Substitute.For<IVersionedCommands<IntellectualPropertyDraft>>();
        commands.Update(id, 3, Arg.Any<IntellectualPropertyDraft>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                Assert.NotNull(database.Database.CurrentTransaction);
                return Task.FromResult<VersionedSaveResult>(
                    new VersionedSaveResult.Saved(new VersionedKey<Guid>(id, 4)));
            });
        var httpContext = RequestWith(content);

        var result = await FanSubPublicCatalogEndpoints.UploadHeaderImage(
            id,
            httpContext,
            3,
            "header.png",
            queries,
            commands,
            context,
            files,
            Configuration());

        Assert.Equal(
            StatusCodes.Status201Created,
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await files.Received(1).Attach(
            FanSubFileTypes.IntellectualPropertyHeaderImages,
            id,
            Arg.Is<IReadOnlyCollection<Guid>>(keys => keys.SequenceEqual(new[] { imageId })),
            Arg.Any<CancellationToken>());
        Assert.Null(database.Database.CurrentTransaction);
        await commands.Received(1).Update(
            id,
            3,
            Arg.Is<IntellectualPropertyDraft>(draft =>
                draft.Name == "Example"
                && draft.Description == "Description"
                && draft.HeaderImageId == Some(imageId)
                && draft.CoverImageId == Some(coverImageId)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task UploadHeaderImageRechecksOwnerInsideSerializableTransaction()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var database = new FanSubContextSqlite(
            new DbContextOptionsBuilder<FanSubContextSqlite>().UseSqlite(connection).Options);
        var context = Substitute.For<IFanSubContext>();
        context.Context.Returns(database);
        var id = Guid.NewGuid();
        var content = TestImages.Png(16, 16);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var lookupCount = 0;
        queries.FindIntellectualProperty(id, Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                lookupCount++;
                if (lookupCount == 2)
                {
                    Assert.NotNull(database.Database.CurrentTransaction);
                    Assert.Equal(
                        System.Data.IsolationLevel.Serializable,
                        database.Database.CurrentTransaction!.GetDbTransaction().IsolationLevel);
                }

                return Task.FromResult(lookupCount == 1
                    ? Some(new IntellectualPropertyListing(id, 3, "Example", "Description", null, false))
                    : None);
            });
        var files = Substitute.For<IModuleFiles>();

        var result = await FanSubPublicCatalogEndpoints.UploadHeaderImage(
            id,
            RequestWith(content),
            3,
            "header.png",
            queries,
            Substitute.For<IVersionedCommands<IntellectualPropertyDraft>>(),
            context,
            files,
            Configuration());

        Assert.IsType<NotFound>(result);
        Assert.Equal(2, lookupCount);
        await files.DidNotReceive().Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>());
        Assert.Null(database.Database.CurrentTransaction);
    }

    [Fact]
    public async Task UploadHeaderImageDoesNotStoreFileWhenOwnerIsDeletedDuringBodyRead()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var database = new WebContextSqlite(
            new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection).Options,
            WebToolsModules.Catalog);
        await database.Database.EnsureCreatedAsync();
        var id = Guid.NewGuid();
        var property = new IntellectualProperty("Example", "Description");
        database.IntellectualProperties.Add(property);
        database.Entry(property).StampVersionedKey(id, 1);
        await database.SaveChangesAsync();

        var files = Substitute.For<IModuleFiles>();
        var commands = new IntellectualPropertyCommands(database, files);
        var catalogQueries = new FanSubCatalogQueries(database);
        var lookupCount = 0;
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindIntellectualProperty(id, Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                lookupCount++;
                if (lookupCount == 2)
                {
                    Assert.NotNull(database.Database.CurrentTransaction);
                    Assert.Equal(
                        System.Data.IsolationLevel.Serializable,
                        database.Database.CurrentTransaction!.GetDbTransaction().IsolationLevel);
                }

                return catalogQueries.FindIntellectualProperty(id, call.Arg<CancellationToken>());
            });

        var content = TestImages.Png(16, 16);
        var body = new PausingReadStream(content);
        var httpContext = RequestWith(content);
        httpContext.Request.Body = body;
        var upload = FanSubPublicCatalogEndpoints.UploadHeaderImage(
            id,
            httpContext,
            1,
            "header.png",
            queries,
            commands,
            database,
            files,
            Configuration());

        var deleted = false;
        try
        {
            await body.ReadStarted.WaitAsync(TimeSpan.FromSeconds(5));
            deleted = await commands.Delete(id);
        }
        finally
        {
            body.ContinueReading();
        }

        var result = await upload;
        Assert.True(deleted);
        Assert.IsType<NotFound>(result);
        Assert.Equal(2, lookupCount);
        await files.DidNotReceive().Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>());
        Assert.Null(database.Database.CurrentTransaction);
    }

    [Fact]
    public async Task UploadHeaderImageRejectsUndecodableImagesBeforeStoringThem()
    {
        var id = Guid.NewGuid();
        var content = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.FindIntellectualProperty(id, Arg.Any<CancellationToken>())
            .Returns(Some(new IntellectualPropertyListing(id, 1, "Example", string.Empty, null, false)));
        var files = Substitute.For<IModuleFiles>();

        var result = await FanSubPublicCatalogEndpoints.UploadHeaderImage(
            id,
            RequestWith(content),
            1,
            null,
            queries,
            Substitute.For<IVersionedCommands<IntellectualPropertyDraft>>(),
            Substitute.For<IFanSubContext>(),
            files,
            Configuration());

        Assert.Equal(
            StatusCodes.Status415UnsupportedMediaType,
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await files.DidNotReceive().Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task HeaderWidgetReturnsOnlyVerifiedPublicCandidates()
    {
        var id = Guid.NewGuid();
        var imageId = Guid.NewGuid();
        var content = TestImages.Png(16, 16);
        var property = new IntellectualPropertyListing(id, 2, "Example", string.Empty, imageId, false);
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.ListPublicHeaderIntellectualProperties(
                Arg.Any<ListRequest>(),
                Arg.Any<CancellationToken>())
            .Returns(new PagedResult<IntellectualPropertyListing>(
                1,
                1,
                1,
                50,
                Some<IEnumerable<IntellectualPropertyListing>>([property])));
        var files = Substitute.For<IModuleFiles>();
        files.OpenScoped(
                FanSubFileTypes.IntellectualPropertyHeaderImages,
                id,
                imageId,
                Arg.Any<int>(),
                Arg.Any<CancellationToken>())
            .Returns(Some(new IModuleFiles.FileContent("image/png", content)));

        var result = await FanSubPublicCatalogEndpoints.HeaderWidget(
            new DefaultHttpContext(),
            queries,
            files,
            Configuration());
        var response = Assert.IsType<JsonHttpResult<FanSubHeaderWidgetResponse>>(result).Value;
        var item = Assert.Single(response!.Items);

        Assert.Equal("Example", item.Title);
        Assert.Equal($"#/fansub/catalog/{id}", item.Href);
        Assert.Equal(
            $"/fansub/catalog/intellectual-properties/{id}/header-images/{imageId}",
            item.ImageUrl);
    }

    private static DefaultHttpContext RequestWith(byte[] content)
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Body = new MemoryStream(content);
        httpContext.Request.ContentLength = content.Length;
        return httpContext;
    }

    private static IOptionsSnapshot<FanSubConfiguration> Configuration()
    {
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        options.Value.Returns(new FanSubConfiguration());
        return options;
    }

}
