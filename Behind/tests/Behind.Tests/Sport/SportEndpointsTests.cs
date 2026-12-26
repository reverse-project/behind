using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Infrastructure.Localization;
using Behind.Sport.Common;
using Behind.Sport.Database;
using Behind.Sport.Domain;
using Behind.Sport.WebApi.Endpoints;
using Behind.Web.Database.Sqlite;
using Behind.Web.Tools;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;

namespace Behind.Tests.Sport;

public class SportEndpointsTests
{
    private static readonly Guid Id = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static IListingQueries<DisciplineListing> Queries()
    {
        var queries = Substitute.For<IListingQueries<DisciplineListing>>();
        queries.List(default!, default).ReturnsForAnyArgs(
            new PagedResult<DisciplineListing>(1, 1, 1, 10, Some<IEnumerable<DisciplineListing>>([new DisciplineListing(Id, "Soccer", "soccer", false)])));
        queries.GetLetters(default!, default).ReturnsForAnyArgs(["S"]);

        return queries;
    }

    [Fact]
    public async Task List_ReturnsThePageWithoutCachingAndPassesTheFilters()
    {
        var queries = Queries();
        var context = new DefaultHttpContext();
        var season = Guid.NewGuid();

        var result = await ResourceEndpoints.List(
            context,
            queries,
            new FakeAuthorizationService(),
            new SportListQuery(2, 5, " so ", "s", false, null, season, null, null, null, null, StatScope.Team),
            static listing => listing.ToResponse());

        var body = Assert.IsType<JsonHttpResult<SportListResponse<DisciplineListingResponse>>>(result).Value!;
        Assert.Equal(["S"], body.Letters);
        Assert.Equal("Soccer", Assert.Single(body.Page.Items).Name);
        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        await queries.Received(1).List(
            new SportListRequest(
                new ListRequest(new Flipper(2, 5), Some("so"), Some("S")),
                DeletionState.Active,
                SportFilter.Empty with { Season = season, Scope = StatScope.Team }),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ListPlayers_ExposesAgeButNotBirthDate()
    {
        var player = new PlayerListing(
            Id,
            Guid.NewGuid(),
            "Soccer",
            "Ada",
            "Lovelace",
            new DateOnly(2000, 12, 10),
            25,
            "British",
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            null,
            false);
        var queries = Substitute.For<IListingQueries<PlayerListing>>();
        queries.List(default!, default).ReturnsForAnyArgs(
            new PagedResult<PlayerListing>(1, 1, 1, 10, Some<IEnumerable<PlayerListing>>([player])));
        queries.GetLetters(default!, default).ReturnsForAnyArgs(["L"]);

        var result = await ResourceEndpoints.ListPlayers(
            new DefaultHttpContext(),
            queries,
            new FakeAuthorizationService(),
            new SportListQuery());

        var body = Assert.IsType<JsonHttpResult<SportListResponse<PlayerPublicListingResponse>>>(result).Value!;
        var publicPlayer = Assert.Single(body.Page.Items);
        Assert.Equal(25, publicPlayer.Age);
        Assert.DoesNotContain("birthDate", JsonSerializer.Serialize(body), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task List_IgnoresTheDeletedSwitchAndManageHonoursIt()
    {
        var queries = Queries();

        var listed = await ResourceEndpoints.List(new DefaultHttpContext(), queries, new FakeAuthorizationService(ManagedListExtensions.DeletedRecordsGrant), new SportListQuery(Deleted: true), static listing => listing.ToResponse());
        var forbidden = await ResourceEndpoints.Manage(new DefaultHttpContext(), queries, new FakeAuthorizationService(), new SportListQuery(Deleted: true), static listing => listing.ToResponse());
        var allowed = await ResourceEndpoints.Manage(new DefaultHttpContext(), queries, new FakeAuthorizationService(ManagedListExtensions.DeletedRecordsGrant), new SportListQuery(Deleted: true), static listing => listing.ToResponse());

        Assert.IsType<JsonHttpResult<SportListResponse<DisciplineListingResponse>>>(listed);
        Assert.Equal(StatusCodes.Status403Forbidden, Assert.IsAssignableFrom<IStatusCodeHttpResult>(forbidden).StatusCode);
        Assert.IsType<JsonHttpResult<SportListResponse<DisciplineListingResponse>>>(allowed);
        await queries.Received(1).List(Arg.Is<SportListRequest>(request => request.State == DeletionState.Deleted), Arg.Any<CancellationToken>());
        await queries.Received(1).List(Arg.Is<SportListRequest>(request => request.State == DeletionState.Active), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task List_UnknownLetterIsABadRequest()
    {
        var result = await ResourceEndpoints.List(new DefaultHttpContext(), Queries(), new FakeAuthorizationService(), new SportListQuery(Letter: "ab"), static listing => listing.ToResponse());

        Assert.IsType<BadRequest>(result);
    }

    [Fact]
    public async Task Create_NormalizesTheDraftAndAnswersTheSavedVersion()
    {
        var commands = Substitute.For<IVersionedCommands<DisciplineDraft>>();
        commands.Create(default!, default).ReturnsForAnyArgs(new VersionedSaveResult.Saved(new VersionedKey<Guid>(Id, 1)));

        var result = await ResourceEndpoints.Create(
            new DisciplineRequest("  Soccer ", " SOCCER "),
            new DefaultHttpContext(),
            commands,
            static request => request.ToDraft(),
            null,
            null);

        Assert.Equal(new VersionedSavedResponse(Id, 1), Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(result).Value);
        await commands.Received(1).Create(new DisciplineDraft("Soccer", "soccer"), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreateAndUpdateNonLocalizedTeamNormalizeTheDraft()
    {
        var commands = Substitute.For<IVersionedCommands<TeamDraft>>();
        commands.Create(Arg.Any<TeamDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(Id, 1)));
        commands.Update(Id, Arg.Any<TeamDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(Id, 2)));
        var request = new TeamRequest(Id, " Team ", " ", " City ", null, null, null, null);
        var expected = new TeamDraft(Id, "Team", null, "City", null, null, null, null);

        var created = await ResourceEndpoints.Create(request, new DefaultHttpContext(), commands,
            static value => value.ToDraft(), null, null);
        var updated = await ResourceEndpoints.Update(Id, request, new DefaultHttpContext(), commands,
            static value => value.ToDraft(), null, null);

        Assert.Equal(new VersionedSavedResponse(Id, 1), Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(created).Value);
        Assert.Equal(new VersionedSavedResponse(Id, 2), Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(updated).Value);
        await commands.Received(1).Create(expected, Arg.Any<CancellationToken>());
        await commands.Received(1).Update(Id, expected, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task CreateAndUpdateRejectUnknownContentLocale()
    {
        await using var context = new WebContextSqlite(
            new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite("Data Source=:memory:").Options,
            WebToolsModules.Catalog);
        var files = Substitute.For<IFileProvider>();
        var directory = Substitute.For<IDirectoryContents>();
        directory.GetEnumerator().Returns(_ => Enumerable.Empty<IFileInfo>().GetEnumerator());
        files.GetDirectoryContents(LocaleCatalog.Directory).Returns(directory);
        var locales = new LocaleCatalog(files);
        var commands = Substitute.For<IVersionedCommands<DisciplineDraft>>();
        var request = new DisciplineRequest("Soccer", "soccer") { ContentLocale = "unknown" };

        Assert.IsType<BadRequest>(await ResourceEndpoints.Create(request, new DefaultHttpContext(), commands,
            static value => value.ToDraft(), context, locales));
        Assert.IsType<BadRequest>(await ResourceEndpoints.Update(Id, request, new DefaultHttpContext(), commands,
            static value => value.ToDraft(), context, locales));
        await commands.DidNotReceiveWithAnyArgs().Create(default!, default);
        await commands.DidNotReceiveWithAnyArgs().Update(default, default!, default);
    }

    [Fact]
    public async Task Update_MapsEveryOutcome()
    {
        var commands = Substitute.For<IVersionedCommands<DisciplineDraft>>();
        var request = new DisciplineRequest("Soccer", "soccer");
        var toDraft = static (DisciplineRequest request) => request.ToDraft();

        commands.Update(Id, Arg.Any<DisciplineDraft>(), default).ReturnsForAnyArgs(new VersionedSaveResult.NotFound());
        Assert.IsType<NotFound>(await ResourceEndpoints.Update(Id, request, new DefaultHttpContext(), commands, toDraft, null, null));

        commands.Update(Id, Arg.Any<DisciplineDraft>(), default).ReturnsForAnyArgs(new VersionedSaveResult.VersionConflict());
        var conflict = Assert.IsType<Conflict<VersionedConflictResponse>>(await ResourceEndpoints.Update(Id, request, new DefaultHttpContext(), commands, toDraft, null, null));
        Assert.Equal(VersionedSaveResultExtensions.VersionConflictReason, conflict.Value!.Reason);

        commands.Update(Id, Arg.Any<DisciplineDraft>(), default).ReturnsForAnyArgs(new VersionedSaveResult.Rejected(SportRejections.Mismatch));
        var rejected = Assert.IsType<Conflict<VersionedConflictResponse>>(await ResourceEndpoints.Update(Id, request, new DefaultHttpContext(), commands, toDraft, null, null));
        Assert.Equal(SportRejections.Mismatch, rejected.Value!.Reason);
    }

    [Fact]
    public async Task DeleteRestoreAndHardDelete_MapTheirResults()
    {
        var commands = Substitute.For<IVersionedCommands<DisciplineDraft>>();
        commands.Delete(Id, default).ReturnsForAnyArgs(true);
        commands.Restore(Id, default).ReturnsForAnyArgs(false);
        commands.HardDelete(Id, default).ReturnsForAnyArgs(HardDeleteResult.Rejected);

        Assert.IsType<NoContent>(await ResourceEndpoints.Delete(Id, new DefaultHttpContext(), commands));
        Assert.IsType<NotFound>(await ResourceEndpoints.Restore(Id, new DefaultHttpContext(), commands));
        Assert.IsType<Conflict>(await ResourceEndpoints.HardDelete(Id, new DefaultHttpContext(), commands));
    }

    [Fact]
    public async Task Details_AnswerFoundOrNotFound()
    {
        var queries = Substitute.For<ISportDetailQueries>();
        var discipline = new DisciplineDetail(new DisciplineListing(Id, "Soccer", "soccer", false), [], [], []);
        queries.Discipline(Id, default).ReturnsForAnyArgs(Some(discipline));
        queries.Team(Id, default).ReturnsForAnyArgs(Task.FromResult<Option<TeamDetail>>(None));

        Assert.Equal(
            new DisciplineDetailResponse(new DisciplineListingResponse(Id, "Soccer", "soccer", false), [], [], []),
            Assert.IsType<JsonHttpResult<DisciplineDetailResponse>>(await DetailEndpoints.Discipline(Id, new DefaultHttpContext(), queries)).Value);
        Assert.IsType<NotFound>(await DetailEndpoints.Team(Id, new DefaultHttpContext(), queries));
    }

    [Fact]
    public async Task Details_MapSeasonMembershipsAndStatisticsWithoutExposingBirthDates()
    {
        var seasonId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var playerId = Guid.NewGuid();
        var pictureId = Guid.NewGuid();
        var logoId = Guid.NewGuid();
        var statTypeId = Guid.NewGuid();
        var season = new SeasonListing(seasonId, Id, "Football", "2026", new DateOnly(2026, 1, 1), null, false);
        var seasonRef = new SeasonRef(seasonId, season.Name, season.StartsOn, season.EndsOn);
        var team = new TeamListing(teamId, Id, "Football", "Team", "T", "City", null, 2000, null, logoId, false);
        var player = new PlayerListing(playerId, Id, "Football", "Ada", "Example", new DateOnly(2000, 1, 1), 26,
            "British", null, null, null, null, null, null, teamId, "Team", null, false);
        var membership = new PlayerSeasonListing(Guid.NewGuid(), playerId, "Ada Example", "Ada", "Example",
            null, null, seasonId, "2026", teamId, "Team", 7, pictureId, false);
        var stat = new StatListing(Guid.NewGuid(), seasonId, "2026", statTypeId, "Goals", "G", StatScope.Player,
            playerId, "Ada Example", "Ada", "Example", 12, false);
        var queries = Substitute.For<ISportDetailQueries>();
        queries.Team(teamId, Arg.Any<CancellationToken>()).Returns(Some(
            new TeamDetail(team, [new TeamSeason(seasonRef, [membership, membership with { PictureId = null }], [stat])])));
        queries.Player(playerId, Arg.Any<CancellationToken>()).Returns(Some(
            new PlayerDetail(PlayerPublicListing.From(player),
                [new PlayerSeasonDetail(seasonRef, membership, [stat]), new PlayerSeasonDetail(seasonRef, null, [])])));
        queries.Season(seasonId, Arg.Any<CancellationToken>()).Returns(Some(
            new SeasonDetail(season, [new SeasonTeam(teamId, "Team", SportFileTypes.TeamImage(logoId), 2)])));
        using var cancellation = new CancellationTokenSource();
        var http = new DefaultHttpContext { RequestAborted = cancellation.Token };

        var teamResponse = Assert.IsType<JsonHttpResult<TeamDetailResponse>>(
            await DetailEndpoints.Team(teamId, http, queries)).Value!;
        Assert.Equal(SportFileTypes.TeamImage(logoId), teamResponse.Team.LogoUrl);
        var teamSeason = Assert.Single(teamResponse.Seasons);
        Assert.Equal(seasonId, teamSeason.Season.Id);
        Assert.Equal(SportFileTypes.PlayerImage(pictureId), teamSeason.Players[0].PictureUrl);
        Assert.Null(teamSeason.Players[1].PictureUrl);
        Assert.Equal(12, Assert.Single(teamSeason.Stats).Value);

        var playerResponse = Assert.IsType<JsonHttpResult<PlayerDetailResponse>>(
            await DetailEndpoints.Player(playerId, http, queries)).Value!;
        Assert.Equal("Ada Example", playerResponse.Player.Name);
        Assert.Equal(26, playerResponse.Player.Age);
        Assert.Equal(7, playerResponse.Seasons[0].Membership!.ShirtNumber);
        Assert.Null(playerResponse.Seasons[1].Membership);
        Assert.DoesNotContain("birthDate", JsonSerializer.Serialize(playerResponse), StringComparison.OrdinalIgnoreCase);

        var seasonResponse = Assert.IsType<JsonHttpResult<SeasonDetailResponse>>(
            await DetailEndpoints.Season(seasonId, http, queries)).Value!;
        Assert.Equal("2026", seasonResponse.Season.Name);
        Assert.Equal(2, Assert.Single(seasonResponse.Teams).PlayerCount);
        Assert.Equal(SportFileTypes.TeamImage(logoId), seasonResponse.Teams[0].LogoUrl);
        await queries.Received(1).Team(teamId, cancellation.Token);
        await queries.Received(1).Player(playerId, cancellation.Token);
        await queries.Received(1).Season(seasonId, cancellation.Token);
    }

    [Fact]
    public async Task Leaderboards_MapEntriesAndReturnNotFoundForMissingData()
    {
        var seasonId = Guid.NewGuid();
        var statTypeId = Guid.NewGuid();
        var playerId = Guid.NewGuid();
        var season = new SeasonListing(seasonId, Id, "Football", "2026", null, null, false);
        var statType = new StatTypeListing(statTypeId, Id, "Football", "Goals", "G", StatScope.Player, true, false);
        var entry = new LeaderboardEntry(1, playerId, "Ada Example", "Ada", "Example", StatScope.Player,
            null, null, "/picture", null, 12);
        var board = new Leaderboard(season, statType, [entry]);
        var queries = Substitute.For<ISportDetailQueries>();
        queries.Leaderboards(seasonId, 5, Arg.Any<CancellationToken>())
            .Returns(Some(new SeasonLeaderboards(season, [board])));
        queries.Leaderboard(seasonId, statTypeId, 5, Arg.Any<CancellationToken>()).Returns(Some(board));
        using var cancellation = new CancellationTokenSource();
        var http = new DefaultHttpContext { RequestAborted = cancellation.Token };

        var boards = Assert.IsType<JsonHttpResult<SeasonLeaderboardsResponse>>(
            await DetailEndpoints.Leaderboards(seasonId, http, queries, 5)).Value!;
        Assert.Equal(seasonId, boards.Season.Id);
        var result = Assert.Single(boards.Boards);
        Assert.Equal("Goals", result.StatType.Name);
        Assert.Equal(playerId, Assert.Single(result.Entries).SubjectId);
        Assert.Equal("/picture", result.Entries[0].PictureUrl);
        var single = Assert.IsType<JsonHttpResult<LeaderboardResponse>>(
            await DetailEndpoints.Leaderboard(seasonId, statTypeId, http, queries, 5)).Value!;
        Assert.Equal(12, Assert.Single(single.Entries).Value);
        await queries.Received(1).Leaderboards(seasonId, 5, cancellation.Token);
        await queries.Received(1).Leaderboard(seasonId, statTypeId, 5, cancellation.Token);

        queries.Player(playerId, Arg.Any<CancellationToken>()).Returns((Option<PlayerDetail>)None);
        queries.Season(seasonId, Arg.Any<CancellationToken>()).Returns((Option<SeasonDetail>)None);
        Assert.IsType<NotFound>(await DetailEndpoints.Player(playerId, http, queries));
        Assert.IsType<NotFound>(await DetailEndpoints.Season(seasonId, http, queries));
    }

    [Theory]
    [InlineData(null, DetailEndpoints.DefaultLeaderboardSize)]
    [InlineData(0, 1)]
    [InlineData(1000, DetailEndpoints.MaxLeaderboardSize)]
    [InlineData(25, 25)]
    public async Task Leaderboards_ClampTheLimit(int? requested, int expected)
    {
        var queries = Substitute.For<ISportDetailQueries>();
        queries.Leaderboards(Id, expected, default).ReturnsForAnyArgs(Task.FromResult<Option<SeasonLeaderboards>>(None));
        queries.Leaderboard(Id, Id, expected, default).ReturnsForAnyArgs(Task.FromResult<Option<Leaderboard>>(None));

        await DetailEndpoints.Leaderboards(Id, new DefaultHttpContext(), queries, requested);
        await DetailEndpoints.Leaderboard(Id, Id, new DefaultHttpContext(), queries, requested);

        await queries.Received(1).Leaderboards(Id, expected, Arg.Any<CancellationToken>());
        await queries.Received(1).Leaderboard(Id, Id, expected, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Drafts_AreValidatedWithDataAnnotations()
    {
        bool Valid(object draft) => Validator.TryValidateObject(draft, new ValidationContext(draft), [], true);

        Assert.True(Valid(new DisciplineRequest("Soccer", "soccer-pro")));
        Assert.False(Valid(new DisciplineRequest("Soccer", "Not A Slug")));
        Assert.False(Valid(new DisciplineRequest("", "soccer")));
        Assert.False(Valid(new TeamRequest(Id, "T", null, null, null, 1500, null, null)));
        Assert.False(Valid(new PlayerRequest(Id, "A", "B", null, null, null, 10, null, null, null)));
        Assert.False(Valid(new PlayerSeasonRequest(Id, Id, Id, 1000, null)));
        Assert.True(Valid(new StatRequest(Id, Id, Id, 3.5)));
    }

    [Fact]
    public void Drafts_NormalizeOptionalText()
    {
        var team = new TeamDraft(Id, " T ", " ", " City ", null, null, "", null).Normalized();
        var player = new PlayerDraft(Id, " A ", " B ", null, " ", null, null, null, null, " bio ").Normalized();

        Assert.Equal(("T", null, "City", null), (team.Name, team.ShortName, team.City, team.Description));
        Assert.Equal(("A", "B", null, "bio"), (player.FirstName, player.LastName, player.Nationality, player.Biography));
        Assert.Equal(new PlayerSeasonDraft(Id, Id, Id, 1, null), new PlayerSeasonDraft(Id, Id, Id, 1, null).Normalized());
        Assert.Equal(new StatDraft(Id, Id, Id, 1), new StatDraft(Id, Id, Id, 1).Normalized());
        Assert.Equal(new SeasonDraft(Id, "S", null, null), new SeasonDraft(Id, " S ", null, null).Normalized());
        Assert.Equal(new PositionDraft(Id, "P", "PP", 1), new PositionDraft(Id, " P ", " PP ", 1).Normalized());
        Assert.Equal(new StatTypeDraft(Id, "P", "PP", StatScope.Team, true), new StatTypeDraft(Id, " P ", " PP ", StatScope.Team, true).Normalized());
    }

    private static IFormFile Form(byte[] content, string name = "pic.png")
    {
        var file = Substitute.For<IFormFile>();
        file.FileName.Returns(name);
        file.Length.Returns(content.LongLength);
        file.OpenReadStream().Returns(_ => new MemoryStream(content));

        return file;
    }

    [Fact]
    public async Task UploadTeamLogo_StoresTheImageAndAnswersItsOwnUrl()
    {
        var files = new FakeModuleFiles();
        var png = TestImages.Png(4, 4);

        var result = await SportImageEndpoints.UploadTeamLogo(Form(png), new DefaultHttpContext(), files);

        var body = Assert.IsType<JsonHttpResult<ImageUploadResponse>>(result).Value!;
        Assert.Equal($"/sport/teams/images/{body.Id}", body.Url);
        Assert.True(await files.Exists(SportFileTypes.Teams, body.Id));
        Assert.False(await files.Exists(SportFileTypes.Players, body.Id));
    }

    [Fact]
    public async Task UploadPlayerPicture_AnswersThePlayerImageUrl()
    {
        var files = new FakeModuleFiles();

        var result = await SportImageEndpoints.UploadPlayerPicture(Form(TestImages.Jpeg(4, 4), "a.jpg"), new DefaultHttpContext(), files);

        var body = Assert.IsType<JsonHttpResult<ImageUploadResponse>>(result).Value!;
        Assert.Equal($"/sport/players/images/{body.Id}", body.Url);
        Assert.True(await files.Exists(SportFileTypes.Players, body.Id));
    }

    [Fact]
    public async Task Upload_RejectsMissingOversizedAndNonImageFiles()
    {
        var files = new FakeModuleFiles();
        var oversized = Substitute.For<IFormFile>();
        oversized.Length.Returns(SportModuleNames.ImageLimit + 1);

        Assert.IsType<BadRequest>(await SportImageEndpoints.UploadTeamLogo(null, new DefaultHttpContext(), files));
        Assert.IsType<BadRequest>(await SportImageEndpoints.UploadTeamLogo(Form([]), new DefaultHttpContext(), files));
        var tooLarge = await SportImageEndpoints.UploadTeamLogo(oversized, new DefaultHttpContext(), files);
        Assert.Equal(new ImageLimitResponse(SportModuleNames.ImageLimit), Assert.IsType<JsonHttpResult<ImageLimitResponse>>(tooLarge).Value);
        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await SportImageEndpoints.UploadTeamLogo(Form([1, 2, 3]), new DefaultHttpContext(), files)).StatusCode);
    }

    [Fact]
    public async Task Images_AreServedOnlyUnderTheirOwnKindOfUrl()
    {
        var files = new FakeModuleFiles();
        var logo = await files.Add(new IModuleFiles.Upload(SportFileTypes.Teams, "l.png", "image/png", TestImages.Png(2, 2)));
        var context = new DefaultHttpContext();

        var served = await SportImageEndpoints.GetTeamLogo(logo, context, files);

        Assert.IsType<FileContentHttpResult>(served);
        Assert.Equal(ImageResponseExtensions.ImmutableCache, context.Response.Headers.CacheControl);
        Assert.IsType<NotFound>(await SportImageEndpoints.GetPlayerPicture(logo, new DefaultHttpContext(), files));
        Assert.IsType<NotFound>(await SportImageEndpoints.GetTeamLogo(Guid.NewGuid(), new DefaultHttpContext(), files));
    }
}
