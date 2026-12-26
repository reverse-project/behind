using System.IO.Compression;
using System.Buffers.Binary;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Storage;
using Behind.Common.WebApi;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi.Configuration;
using Behind.FanSub.WebApi.Endpoints;
using Behind.Tests.Helpers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.Security.Claims;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubWorkflowEndpointsTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData(" all ", null)]
    [InlineData(" ACTIVE ", false)]
    [InlineData("inactive", true)]
    public async Task WorkTeamAssignmentsFilterByNormalizedTeamStatus(string? status, bool? deleted)
    {
        var workId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var catalog = Substitute.For<IFanSubCatalogQueries>();
        var assignments = Substitute.For<IFanSubWorkTeamAssignmentQueries>();
        var authorization = Substitute.For<IAuthorizationService>();
        var http = new DefaultHttpContext();
        catalog.FindWork(workId, http.RequestAborted).Returns(None);
        Assert.IsType<NotFound>(await FanSubWorkTeamAssignmentEndpoints.List(
            workId, http, catalog, assignments, authorization, teamStatus: status));
        catalog.FindWork(workId, http.RequestAborted).Returns(Some(new WorkListing(
            workId, 1, Guid.NewGuid(), "Property", "Work", "", WorkKind.Manga, false)));
        var row = new WorkTeamAssignmentListing(Guid.NewGuid(), 3, workId, teamId, 2, "Team", "T", deleted ?? false);
        assignments.ListForWork(workId, Arg.Any<ListRequest>(), Arg.Any<Option<bool>>(), http.RequestAborted)
            .Returns(new PagedResult<WorkTeamAssignmentListing>(1, 2, 1, 10, Some<IEnumerable<WorkTeamAssignmentListing>>([row])));

        var response = Assert.IsType<JsonHttpResult<WorkTeamAssignmentsResponse>>(
            await FanSubWorkTeamAssignmentEndpoints.List(workId, http, catalog, assignments, authorization,
                2, 10, " team ", status)).Value!;
        Assert.Equal(teamId, Assert.Single(response.Items.Items).TeamId);
        await assignments.Received(1).ListForWork(workId,
            Arg.Is<ListRequest>(request => request.Search == Some("team") && request.Flipper.Index == 2),
            deleted.ToOption(), http.RequestAborted);
    }

    [Fact]
    public async Task ReorderRejectsInvalidOrDuplicatePageObservations()
    {
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        var http = new DefaultHttpContext();
        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        ReorderReleasePagesRequest?[] invalid =
        [
            null,
            new(0, []),
            new(1, null),
            new(1, [new(Guid.Empty, 1)]),
            new(1, [new(pageId, 0)]),
            new(1, [new(pageId, 1), new(pageId, 1)])
        ];
        foreach (var request in invalid)
        {
            Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.Reorder(releaseId, http, request, commands));
        }
        ReorderLegacyReleasePagesRequest?[] invalidLegacy =
        [
            null,
            new(0, []),
            new(1, null),
            new(1, [Guid.Empty]),
            new(1, [pageId, pageId])
        ];
        foreach (var request in invalidLegacy)
        {
            Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.ReorderLegacy(releaseId, http, request, commands));
        }
        await commands.DidNotReceiveWithAnyArgs().Reorder(default, default, default!, default);
        await commands.DidNotReceiveWithAnyArgs().ReorderLegacy(default, default, default!, default);
    }

    [Fact]
    public async Task PageLifecycleForwardsObservationsAndMapsResults()
    {
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        var http = new DefaultHttpContext();
        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var request = new ReleasePageObservedLifecycleRequest(3, 4, 5);
        var saved = new VersionedSaveResult.Saved(new VersionedKey<Guid>(pageId, 4));
        commands.DeleteDraftPageObserved(releaseId, 3, pageId, 4, 5, http.RequestAborted)
            .Returns(saved, new VersionedSaveResult.VersionConflict());
        commands.RestoreDraftPageObserved(releaseId, 3, pageId, 4, 5, http.RequestAborted)
            .Returns(saved, new VersionedSaveResult.NotFound());
        commands.HardDeletePageObserved(releaseId, 3, pageId, 4, 5, http.RequestAborted)
            .Returns(HardDeleteResult.Deleted, HardDeleteResult.NotFound, HardDeleteResult.Rejected);

        Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.DeleteDraftPageObserved(releaseId, pageId, http, null, commands));
        Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.RestoreDraftPageObserved(releaseId, pageId, http, null, commands));
        Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.HardDeletePageObserved(releaseId, pageId, http, null, commands));
        Assert.IsType<NoContent>(await FanSubReleasePageEndpoints.DeleteDraftPageObserved(releaseId, pageId, http, request, commands));
        Assert.IsType<Conflict<VersionedConflictResponse>>(await FanSubReleasePageEndpoints.DeleteDraftPageObserved(releaseId, pageId, http, request, commands));
        Assert.IsType<NoContent>(await FanSubReleasePageEndpoints.RestoreDraftPageObserved(releaseId, pageId, http, request, commands));
        Assert.IsType<NotFound>(await FanSubReleasePageEndpoints.RestoreDraftPageObserved(releaseId, pageId, http, request, commands));
        Assert.IsType<NoContent>(await FanSubReleasePageEndpoints.HardDeletePageObserved(releaseId, pageId, http, request, commands));
        Assert.IsType<NotFound>(await FanSubReleasePageEndpoints.HardDeletePageObserved(releaseId, pageId, http, request, commands));
        Assert.IsType<Conflict>(await FanSubReleasePageEndpoints.HardDeletePageObserved(releaseId, pageId, http, request, commands));
        await commands.Received(3).HardDeletePageObserved(releaseId, 3, pageId, 4, 5, http.RequestAborted);
    }

    [Fact]
    public void LifecycleResultsMapToHttpResponses()
    {
        Assert.IsType<NoContent>(VersionedLifecycleResult.Applied.ToResult());
        Assert.IsType<NotFound>(VersionedLifecycleResult.NotFound.ToResult());
        Assert.Equal(VersionedSaveResultExtensions.VersionConflictReason,
            Assert.IsType<Conflict<VersionedConflictResponse>>(VersionedLifecycleResult.Conflict.ToResult()).Value!.Reason);
        Assert.Equal("operation-rejected",
            Assert.IsType<Conflict<VersionedConflictResponse>>(VersionedLifecycleResult.Rejected.ToResult()).Value!.Reason);
        VersionedLifecycleSnapshot? snapshot = null;
        Assert.IsType<NotFound>(snapshot.ToResult());
        snapshot = new VersionedLifecycleSnapshot(2, false, 3);
        Assert.Equal(snapshot, Assert.IsType<JsonHttpResult<VersionedLifecycleSnapshot>>(snapshot.ToResult()).Value);
    }

    [Fact]
    public async Task ReorderAndLegacyDeleteMapSuccessfulAndConflictingResults()
    {
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        var http = new DefaultHttpContext();
        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var saved = new VersionedSaveResult.Saved(new VersionedKey<Guid>(pageId, 2));
        commands.Reorder(releaseId, 1, Arg.Any<IReadOnlyList<ReleasePageOrderItem>>(), http.RequestAborted)
            .Returns(saved, new VersionedSaveResult.VersionConflict());
        commands.ReorderLegacy(releaseId, 1, Arg.Any<IReadOnlyList<Guid>>(), http.RequestAborted)
            .Returns(saved, new VersionedSaveResult.VersionConflict());
        commands.DeleteDraftPageLegacy(releaseId, 1, pageId, http.RequestAborted)
            .Returns(saved, new VersionedSaveResult.VersionConflict());
        var current = new ReorderReleasePagesRequest(1, [new(pageId, 2)]);
        var legacy = new ReorderLegacyReleasePagesRequest(1, [pageId]);
        Assert.IsType<NoContent>(await FanSubReleasePageEndpoints.Reorder(releaseId, http, current, commands));
        Assert.IsType<Conflict<VersionedConflictResponse>>(await FanSubReleasePageEndpoints.Reorder(releaseId, http, current, commands));
        Assert.IsType<NoContent>(await FanSubReleasePageEndpoints.ReorderLegacy(releaseId, http, legacy, commands));
        Assert.IsType<Conflict<VersionedConflictResponse>>(await FanSubReleasePageEndpoints.ReorderLegacy(releaseId, http, legacy, commands));
        Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.DeleteDraftPageLegacy(releaseId, pageId, http, null, commands));
        Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.DeleteDraftPageLegacy(releaseId, pageId, http, new(0), commands));
        Assert.IsType<NoContent>(await FanSubReleasePageEndpoints.DeleteDraftPageLegacy(releaseId, pageId, http, new(1), commands));
        Assert.IsType<Conflict<VersionedConflictResponse>>(await FanSubReleasePageEndpoints.DeleteDraftPageLegacy(releaseId, pageId, http, new(1), commands));
    }

    [Fact]
    public async Task PageUploadValidatesRequestAndMapsCommandResults()
    {
        var releaseId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var identity = Substitute.For<IModuleIdentity>();
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        var config = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        config.Value.Returns(new FanSubConfiguration { MaxPageImageBytes = 4, MaxDecodedPagePixels = 100 });
        var http = new DefaultHttpContext();
        Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.Upload(teamId, releaseId, http, 0, "x.png", identity, commands, config));
        http.Request.ContentLength = 5;
        Assert.Equal(413, Assert.IsType<JsonHttpResult<ReleasePageLimitResponse>>(
            await FanSubReleasePageEndpoints.Upload(teamId, releaseId, http, 1, "x.png", identity, commands, config)).StatusCode);
        http.Request.ContentLength = null;
        identity.UserId(http).Returns(None);
        Assert.IsType<UnauthorizedHttpResult>(await FanSubReleasePageEndpoints.Upload(teamId, releaseId, http, 1, "x.png", identity, commands, config));
        identity.UserId(http).Returns(Some(userId));
        var feature = Substitute.For<IHttpMaxRequestBodySizeFeature>();
        http.Features.Set(feature);
        http.Request.Body = new MemoryStream([1, 2, 3, 4, 5]);
        Assert.Equal(413, Assert.IsType<JsonHttpResult<ReleasePageLimitResponse>>(
            await FanSubReleasePageEndpoints.Upload(teamId, releaseId, http, 1, "x.png", identity, commands, config)).StatusCode);
        Assert.Equal(4, feature.MaxRequestBodySize);
        http.Request.Body = new MemoryStream();
        Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.Upload(teamId, releaseId, http, 1, "x.png", identity, commands, config));
        var page = new ReleasePageListing(Guid.NewGuid(), 2, releaseId, 1, Guid.NewGuid(), "x.png", 0);
        commands.Upload(releaseId, 1, teamId, userId, "x.png", Arg.Any<byte[]>(), 4, 100, http.RequestAborted)
            .Returns(new ReleasePageUploadResult.Failed(new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleasePageImage)),
                new ReleasePageUploadResult.Failed(new VersionedSaveResult.VersionConflict()),
                new ReleasePageUploadResult.Saved(page));
        http.Request.Body = new MemoryStream([1, 2]);
        Assert.Equal(415, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.Upload(teamId, releaseId, http, 1, "x.png", identity, commands, config)).StatusCode);
        http.Request.Body.Position = 0;
        Assert.IsType<Conflict<VersionedConflictResponse>>(
            await FanSubReleasePageEndpoints.Upload(teamId, releaseId, http, 1, "x.png", identity, commands, config));
        http.Request.Body.Position = 0;
        var created = Assert.IsType<Created<ReleasePageUploadResponse>>(
            await FanSubReleasePageEndpoints.Upload(teamId, releaseId, http, 1, "x.png", identity, commands, config));
        Assert.Equal(page.Id, created.Value!.Id);
        Assert.Equal(page.ImageId, created.Value.ImageId);
    }

    [Fact]
    public async Task PublishedDeliveriesRequireCurrentReleaseAndMatchItsVersion()
    {
        var id = Guid.NewGuid();
        var queries = Substitute.For<IFanSubReleaseDeliveryQueries>();
        var catalog = Substitute.For<IFanSubCatalogQueries>();
        var http = new DefaultHttpContext();
        Assert.IsType<NotFound>(await FanSubReleaseDeliveryEndpoints.ListPublished(id, http, queries, catalog));
        var release = new ReleaseListing(id, 3, Guid.NewGuid(), "Chapter", Guid.NewGuid(), "Work",
            Guid.NewGuid(), "Property", "en", ReleaseStatus.Published, "", false);
        catalog.ResolvePublicReleases(Arg.Any<IReadOnlyCollection<Guid>>(), http.RequestAborted)
            .Returns([release]);
        queries.ListPublished(id, http.RequestAborted)
            .Returns((Option<IReadOnlyList<ReleaseDeliveryListing>>)None);
        Assert.IsType<NotFound>(await FanSubReleaseDeliveryEndpoints.ListPublished(id, http, queries, catalog));
        var file = new ReleaseDeliveryListing(Guid.NewGuid(), 1, id, 2, ReleaseDeliveryKind.File, "file.zip", Guid.NewGuid(), null);
        queries.ListPublished(id, http.RequestAborted)
            .Returns(Some<IReadOnlyList<ReleaseDeliveryListing>>([file]));
        Assert.IsType<Conflict>(await FanSubReleaseDeliveryEndpoints.ListPublished(id, http, queries, catalog));
        var link = new ReleaseDeliveryListing(Guid.NewGuid(), 1, id, 3, ReleaseDeliveryKind.WebLink, "link", null, "https://example.org");
        queries.ListPublished(id, http.RequestAborted)
            .Returns(Some<IReadOnlyList<ReleaseDeliveryListing>>([file with { ReleaseVersion = 3 }, link]));

        var response = Assert.IsType<JsonHttpResult<ReleaseDeliveriesResponse>>(
            await FanSubReleaseDeliveryEndpoints.ListPublished(id, http, queries, catalog)).Value!;
        Assert.Equal(release, response.Release);
        Assert.Equal($"/fansub/reader/releases/{id}/deliveries/{file.Id}/file", response.Items[0].DownloadUrl);
        Assert.Null(response.Items[1].DownloadUrl);
        Assert.Equal("https://example.org", response.Items[1].Address);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task DraftDeliveriesValidateVersionAndProtectDeletedItems()
    {
        var releaseId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var http = new DefaultHttpContext();
        var queries = Substitute.For<IFanSubReleaseDeliveryQueries>();
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant)
            .Returns(AuthorizationResult.Failed());
        Assert.IsType<BadRequest>(await FanSubReleaseDeliveryEndpoints.ListDraft(releaseId, 0, http, queries, authorization));
        Assert.Equal(403, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleaseDeliveryEndpoints.ListDraft(releaseId, 2, http, queries, authorization, true)).StatusCode);
        await queries.DidNotReceiveWithAnyArgs().ListDraft(default, default, default, default);

        var file = new ReleaseDeliveryListing(itemId, 3, releaseId, 2,
            ReleaseDeliveryKind.File, "file.zip", Guid.NewGuid(), null, 7);
        queries.ListDraft(releaseId, 2, http.RequestAborted, DeletionState.Active)
            .Returns(Some<IReadOnlyList<ReleaseDeliveryListing>>([file]));
        var result = Assert.IsType<JsonHttpResult<ReleaseDeliveriesResponse>>(
            await FanSubReleaseDeliveryEndpoints.ListDraft(releaseId, 2, http, queries, authorization));
        var row = Assert.Single(result.Value!.Items);
        Assert.Equal($"/fansub/manage/releases/{releaseId}/deliveries/{itemId}/file?releaseVersion=2", row.DownloadUrl);
        Assert.Equal(7, row.LifecycleToken);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task DeliveryLinkAndDeletionForwardIdentityVersionsAndConflicts()
    {
        var releaseId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var http = new DefaultHttpContext();
        var identity = Substitute.For<IModuleIdentity>();
        var commands = Substitute.For<IFanSubReleaseDeliveryCommands>();
        var request = new CreateReleaseDeliveryLinkRequest(2, teamId, "site", "https://example.test");
        identity.UserId(http).Returns(None);
        Assert.IsType<UnauthorizedHttpResult>(await FanSubReleaseDeliveryEndpoints.AddLink(
            releaseId, request, http, identity, commands));
        identity.UserId(http).Returns(Some(accountId));
        commands.AddLink(releaseId, 2, teamId, accountId, request.Name, request.Address, http.RequestAborted)
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(itemId, 3)),
                new VersionedSaveResult.VersionConflict());
        var created = Assert.IsType<Created<VersionedSavedResponse>>(await FanSubReleaseDeliveryEndpoints.AddLink(
            releaseId, request, http, identity, commands));
        Assert.Equal(new VersionedSavedResponse(itemId, 3), created.Value);
        Assert.IsType<Conflict<VersionedConflictResponse>>(await FanSubReleaseDeliveryEndpoints.AddLink(
            releaseId, request, http, identity, commands));

        commands.Delete(releaseId, 2, itemId, 3, http.RequestAborted)
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(itemId, 3)),
                new VersionedSaveResult.VersionConflict());
        commands.DeleteObserved(releaseId, 2, itemId, 3, 5, http.RequestAborted)
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(itemId, 3)),
                new VersionedSaveResult.VersionConflict());
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var deleted = await FanSubReleaseDeliveryEndpoints.Delete(
                releaseId, itemId, new DeleteReleaseDeliveryRequest(2, 3), http, commands);
            var observed = await FanSubReleaseDeliveryEndpoints.DeleteObserved(
                releaseId, itemId, new DeleteReleaseDeliveryObservedRequest(2, 3, 5), http, commands);
            Assert.Equal(attempt == 0 ? 204 : 409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(deleted).StatusCode);
            Assert.Equal(attempt == 0 ? 204 : 409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(observed).StatusCode);
        }
        await commands.Received(2).DeleteObserved(releaseId, 2, itemId, 3, 5, http.RequestAborted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EditorCreationMapsSavedAndConflictResults(bool saved)
    {
        var releaseId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var id = Guid.NewGuid();
        var http = new DefaultHttpContext();
        var checklist = Substitute.For<IVersionedCommands<ReleaseChecklistItemDraft>>();
        var teams = Substitute.For<IVersionedCommands<ReleaseTeamMembershipDraft>>();
        VersionedSaveResult outcome = saved
            ? new VersionedSaveResult.Saved(new VersionedKey<Guid>(id, 1))
            : new VersionedSaveResult.VersionConflict();
        checklist.Create(Arg.Any<ReleaseChecklistItemDraft>(), Arg.Any<CancellationToken>()).Returns(outcome);
        teams.Create(Arg.Any<ReleaseTeamMembershipDraft>(), Arg.Any<CancellationToken>()).Returns(outcome);

        var itemResult = await FanSubReleaseEditorEndpoints.CreateChecklistItem(
            releaseId, new CreateReleaseChecklistItemRequest(2, "Translate", "en-US", false), http, checklist, default);
        var teamResult = await FanSubReleaseEditorEndpoints.AddTeamMembership(
            releaseId, new AddReleaseTeamMembershipRequest(teamId, 2, 3), http, teams, default);

        Assert.Equal(saved ? 201 : 409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(itemResult).StatusCode);
        Assert.Equal(saved ? 201 : 409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(teamResult).StatusCode);
        await checklist.Received(1).Create(new ReleaseChecklistItemDraft(releaseId, 2, "Translate", "en-US", false), default);
        await teams.Received(1).Create(new ReleaseTeamMembershipDraft(releaseId, 2, teamId, 3), default);
    }

    [Fact]
    public async Task DeliveryDownloadsRejectMissingOrNonFileAndHandleStorageOutcomes()
    {
        var releaseId = Guid.NewGuid();
        var itemId = Guid.NewGuid();
        var fileId = Guid.NewGuid();
        var queries = Substitute.For<IFanSubReleaseDeliveryQueries>();
        var files = Substitute.For<IModuleFiles>();
        var config = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        config.Value.Returns(new FanSubConfiguration { MaxReleaseArchiveBytes = 100 });
        var http = new DefaultHttpContext();
        queries.ListPublished(releaseId, http.RequestAborted)
            .Returns((Option<IReadOnlyList<ReleaseDeliveryListing>>)None);
        Assert.IsType<NotFound>(await FanSubReleaseDeliveryEndpoints.DownloadPublished(releaseId, itemId, http, queries, files, config));
        var item = new ReleaseDeliveryListing(itemId, 1, releaseId, 1, ReleaseDeliveryKind.WebLink, "file.zip", null, "https://example.org");
        queries.ListPublished(releaseId, http.RequestAborted)
            .Returns(Some<IReadOnlyList<ReleaseDeliveryListing>>([item]));
        Assert.IsType<NotFound>(await FanSubReleaseDeliveryEndpoints.DownloadPublished(releaseId, itemId, http, queries, files, config));
        item = item with { Kind = ReleaseDeliveryKind.File };
        queries.ListPublished(releaseId, http.RequestAborted)
            .Returns(Some<IReadOnlyList<ReleaseDeliveryListing>>([item]));
        Assert.IsType<NotFound>(await FanSubReleaseDeliveryEndpoints.DownloadPublished(releaseId, itemId, http, queries, files, config));
        item = item with { FileId = fileId };
        queries.ListPublished(releaseId, http.RequestAborted)
            .Returns(Some<IReadOnlyList<ReleaseDeliveryListing>>([item]));
        files.OpenScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, 100, http.RequestAborted)
            .Returns((Option<IModuleFiles.FileContent>)None);
        Assert.IsType<NotFound>(await FanSubReleaseDeliveryEndpoints.DownloadPublished(releaseId, itemId, http, queries, files, config));
        files.OpenScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, 100, http.RequestAborted)
            .Returns(_ => Task.FromException<Option<IModuleFiles.FileContent>>(new ContentSizeLimitExceededException()));
        var tooLarge = Assert.IsType<JsonHttpResult<ReleaseArchiveLimitResponse>>(
            await FanSubReleaseDeliveryEndpoints.DownloadPublished(releaseId, itemId, http, queries, files, config));
        Assert.Equal(413, tooLarge.StatusCode);
        files.OpenScoped(FanSubFileTypes.ReleaseDeliveryFiles, releaseId, fileId, 100, http.RequestAborted)
            .Returns(Some(new IModuleFiles.FileContent("application/zip", [1, 2, 3])));
        var result = Assert.IsType<FileContentHttpResult>(
            await FanSubReleaseDeliveryEndpoints.DownloadPublished(releaseId, itemId, http, queries, files, config));
        Assert.Equal("file.zip", result.FileDownloadName);
        Assert.Equal(new byte[] { 1, 2, 3 }, result.FileContents.ToArray());
    }

    [Fact]
    public async Task DeliveryUploadChecksLengthIdentityAndForwardsContent()
    {
        var releaseId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var deliveryId = Guid.NewGuid();
        var identity = Substitute.For<IModuleIdentity>();
        var commands = Substitute.For<IFanSubReleaseDeliveryCommands>();
        var config = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        config.Value.Returns(new FanSubConfiguration { MaxReleaseArchiveBytes = 4 });
        var http = new DefaultHttpContext();
        Assert.IsType<BadRequest>(await FanSubReleaseDeliveryEndpoints.Upload(releaseId, teamId, 0, "x.zip", http, identity, commands, config));
        http.Request.ContentLength = 5;
        var tooLarge = Assert.IsType<JsonHttpResult<ReleaseArchiveLimitResponse>>(
            await FanSubReleaseDeliveryEndpoints.Upload(releaseId, teamId, 1, "x.zip", http, identity, commands, config));
        Assert.Equal(413, tooLarge.StatusCode);
        http.Request.ContentLength = null;
        identity.UserId(http).Returns(None);
        Assert.IsType<UnauthorizedHttpResult>(await FanSubReleaseDeliveryEndpoints.Upload(releaseId, teamId, 1, "x.zip", http, identity, commands, config));
        identity.UserId(http).Returns(Some(userId));
        http.Request.Body = new MemoryStream([1, 2, 3, 4, 5]);
        tooLarge = Assert.IsType<JsonHttpResult<ReleaseArchiveLimitResponse>>(
            await FanSubReleaseDeliveryEndpoints.Upload(releaseId, teamId, 1, "x.zip", http, identity, commands, config));
        Assert.Equal(413, tooLarge.StatusCode);
        http.Request.Body = new MemoryStream();
        Assert.IsType<BadRequest>(await FanSubReleaseDeliveryEndpoints.Upload(releaseId, teamId, 1, "x.zip", http, identity, commands, config));
        http.Request.Body = new MemoryStream([1, 2]);
        commands.AddFile(releaseId, 1, teamId, userId, "x.zip", Arg.Any<byte[]>(), 4, http.RequestAborted)
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(deliveryId, 1)));
        var created = Assert.IsType<Created<VersionedSavedResponse>>(
            await FanSubReleaseDeliveryEndpoints.Upload(releaseId, teamId, 1, "x.zip", http, identity, commands, config));
        Assert.Equal(new VersionedSavedResponse(deliveryId, 1), created.Value);
        await commands.Received(1).AddFile(releaseId, 1, teamId, userId, "x.zip",
            Arg.Is<byte[]>(bytes => bytes.SequenceEqual(new byte[] { 1, 2 })), 4, http.RequestAborted);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompleteReleaseForwardsIdentityPermissionsAndLimits(bool canModerate)
    {
        var id = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var savedId = Guid.NewGuid();
        var http = new DefaultHttpContext();
        using var cancellation = new CancellationTokenSource();
        var identity = Substitute.For<IModuleIdentity>();
        var authorization = Substitute.For<IAuthorizationService>();
        var commands = Substitute.For<IFanSubReleaseCompletionCommands>();
        var config = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        config.Value.Returns(new FanSubConfiguration { MaxPageImageBytes = 100, MaxReleaseArchiveBytes = 1000 });
        var request = new SubmitReleaseRequest(teamId, 3);

        identity.UserId(http).Returns(None);
        Assert.IsType<UnauthorizedHttpResult>(await FanSubReleaseEditorEndpoints.Complete(
            id, request, http, identity, authorization, commands, config, cancellation.Token));
        identity.UserId(http).Returns(Some(accountId));
        authorization.AuthorizeAsync(http.User, null, FanSubModuleNames.ReleaseSubmissionModerationGrant)
            .Returns(canModerate ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        commands.Complete(id, 3, teamId, accountId, canModerate, 100, 1000, cancellation.Token)
            .Returns((new VersionedSaveResult.Saved(new VersionedKey<Guid>(savedId, 4)), true));

        var result = Assert.IsType<Ok<CompleteReleaseResponse>>(await FanSubReleaseEditorEndpoints.Complete(
            id, request, http, identity, authorization, commands, config, cancellation.Token));
        Assert.Equal(new CompleteReleaseResponse(savedId, 4, true), result.Value);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
        await commands.Received(1).Complete(id, 3, teamId, accountId, canModerate, 100, 1000, cancellation.Token);
    }

    [Theory]
    [InlineData(FanSubRejections.ReleaseArchiveTooLarge)]
    [InlineData(FanSubRejections.ReleaseDeliveryTooLarge)]
    [InlineData(FanSubRejections.ReleasePageTooLarge)]
    [InlineData("other-rejection")]
    public async Task CompleteReleaseMapsLimitAndOtherFailures(string reason)
    {
        var identity = Substitute.For<IModuleIdentity>();
        var authorization = Substitute.For<IAuthorizationService>();
        var commands = Substitute.For<IFanSubReleaseCompletionCommands>();
        var config = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        config.Value.Returns(new FanSubConfiguration { MaxPageImageBytes = 100, MaxReleaseArchiveBytes = 1000 });
        var http = new DefaultHttpContext();
        identity.UserId(http).Returns(Some(Guid.NewGuid()));
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>())
            .Returns(AuthorizationResult.Failed());
        commands.Complete(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<bool>(),
                Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns((new VersionedSaveResult.Rejected(reason), false));

        var result = await FanSubReleaseEditorEndpoints.Complete(
            Guid.NewGuid(), new SubmitReleaseRequest(Guid.NewGuid(), 1), http, identity, authorization,
            commands, config, CancellationToken.None);
        if (reason == FanSubRejections.ReleasePageTooLarge)
        {
            var limited = Assert.IsType<JsonHttpResult<ReleasePageLimitResponse>>(result);
            Assert.Equal(413, limited.StatusCode);
            Assert.Equal(new ReleasePageLimitResponse(100), limited.Value);
        }
        else if (reason is FanSubRejections.ReleaseArchiveTooLarge or FanSubRejections.ReleaseDeliveryTooLarge)
        {
            var limited = Assert.IsType<JsonHttpResult<ReleaseArchiveLimitResponse>>(result);
            Assert.Equal(413, limited.StatusCode);
            Assert.Equal(new ReleaseArchiveLimitResponse(1000), limited.Value);
        }
        else
        {
            Assert.Equal(reason, Assert.IsType<Conflict<VersionedConflictResponse>>(result).Value!.Reason);
        }
    }

    [Fact]
    public async Task EditorChoicesValidateSearchAndForwardPaging()
    {
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var users = Substitute.For<IModuleUsers>();
        var http = new DefaultHttpContext();
        queries.ListTranslationWorkUnits(Arg.Any<ListRequest>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<TranslationWorkUnitListing>(0, 2, 0, 10, None));
        queries.ListTeams(Arg.Any<ListRequest>(), Arg.Any<DeletionState>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<FanSubTeamListing>(0, 2, 0, 10, None));
        Assert.IsType<BadRequest>(await FanSubReleaseEditorEndpoints.ListWorkUnitChoices(http, queries, search: new string('x', 101)));
        Assert.IsType<BadRequest>(await FanSubReleaseEditorEndpoints.ListTeamChoices(http, queries, search: new string('x', 101)));
        Assert.IsType<JsonHttpResult<TranslationWorkUnitsResponse>>(
            await FanSubReleaseEditorEndpoints.ListWorkUnitChoices(http, queries, 2, 10, "work"));
        Assert.IsType<JsonHttpResult<TranslationTeamsResponse>>(
            await FanSubReleaseEditorEndpoints.ListTeamChoices(http, queries, 2, 10, "team"));
        await queries.Received(1).ListTranslationWorkUnits(
            Arg.Is<ListRequest>(r => r.Flipper.Index == 2 && r.Flipper.Size == 10 && r.Search == Some("work")),
            Arg.Any<CancellationToken>());
        await queries.Received(1).ListTeams(
            Arg.Is<ListRequest>(r => r.Flipper.Index == 2 && r.Flipper.Size == 10 && r.Search == Some("team")),
            DeletionState.Active, Arg.Any<CancellationToken>());
        Assert.IsType<BadRequest>(await FanSubReleaseEditorEndpoints.SearchAccounts(http, users, null));
        Assert.IsType<BadRequest>(await FanSubReleaseEditorEndpoints.SearchAccounts(http, users, "a"));
        Assert.IsType<BadRequest>(await FanSubReleaseEditorEndpoints.SearchAccounts(http, users, new string('x', 101)));
        Assert.IsType<JsonHttpResult<TranslationAccountChoicesResponse>>(
            await FanSubReleaseEditorEndpoints.SearchAccounts(http, users, " Alice "));
        await users.Received(1).SearchPublicLabels("Alice", 20, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task ChecklistPublishesReadinessForSignedInEditors(bool canModerate, bool canPublish)
    {
        var id = Guid.NewGuid();
        var userId = Guid.NewGuid();
        var http = new DefaultHttpContext();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var submissions = Substitute.For<IFanSubReleaseSubmissionQueries>();
        var identity = Substitute.For<IModuleIdentity>();
        var authorization = Substitute.For<IAuthorizationService>();
        var completion = Substitute.For<IFanSubReleaseCompletionCommands>();
        queries.ListReleaseChecklistItems(id, 2, Arg.Any<ListRequest>(), Arg.Any<DeletionState>(),
                Arg.Any<CancellationToken>(), Arg.Any<Option<bool>>())
            .Returns(new PagedResult<ReleaseChecklistItemListing>(0, 1, 0, 10, None));
        var progress = new ReleaseChecklistProgress(2, 1, 50);
        queries.GetReleaseChecklistProgress(id, 2, Arg.Any<CancellationToken>()).Returns(Some(progress));
        submissions.IsSubmitted(id, 2, Arg.Any<CancellationToken>()).Returns(true);
        identity.UserId(http).Returns(Some(userId));
        authorization.AuthorizeAsync(http.User, null, FanSubModuleNames.ReleaseSubmissionModerationGrant)
            .Returns(canModerate ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        completion.CanPublishImmediately(id, 2, userId, canModerate, Arg.Any<CancellationToken>()).Returns(canPublish);

        var response = Assert.IsType<JsonHttpResult<ReleaseChecklistItemsResponse>>(
            await FanSubReleaseEditorEndpoints.ListChecklistItems(
                id, 2, http, queries, submissions, identity, authorization, completion)).Value!;
        Assert.Equal(progress, response.Progress);
        Assert.True(response.IsSubmitted);
        Assert.Equal(canPublish, response.CanPublishImmediately);
        await completion.Received(1).CanPublishImmediately(id, 2, userId, canModerate, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task DiscardReleaseForwardsObservedVersionAndCancellation()
    {
        var commands = Substitute.For<IFanSubReleaseCommands>();
        var id = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        commands.Discard(id, 4, cancellation.Token).Returns(new VersionedSaveResult.VersionConflict());
        var result = await FanSubReleaseEndpoints.Discard(id, new DiscardReleaseDraftRequest(4), commands, cancellation.Token);
        Assert.Equal(409, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).Discard(id, 4, cancellation.Token);
    }

    [Fact]
    public async Task ReleaseEditorListsForwardFiltersAndRejectInvalidInput()
    {
        var queries = Substitute.For<IFanSubCatalogQueries>();
        var submissions = Substitute.For<IFanSubReleaseSubmissionQueries>();
        queries.ListReleaseTeamMemberships(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<ListRequest>(),
                Arg.Any<DeletionState>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<ReleaseTeamMembershipListing>(0, 1, 0, 10, None));
        queries.ListReleaseChecklistItems(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<ListRequest>(),
                Arg.Any<DeletionState>(), Arg.Any<CancellationToken>(), Arg.Any<Option<bool>>())
            .Returns(new PagedResult<ReleaseChecklistItemListing>(0, 1, 0, 10, None));
        queries.ListReleaseCredits(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<ListRequest>(),
                Arg.Any<DeletionState>(), Arg.Any<CancellationToken>(), Arg.Any<Option<ReleaseCreditScope>>())
            .Returns(new PagedResult<ReleaseCreditListing>(0, 1, 0, 10, None));
        queries.GetReleaseChecklistProgress(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns((Option<ReleaseChecklistProgress>)None);
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(None);
        var authorization = Substitute.For<IAuthorizationService>();
        var completion = Substitute.For<IFanSubReleaseCompletionCommands>();
        var id = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        var http = new DefaultHttpContext { RequestAborted = cancellation.Token };

        await FanSubReleaseEditorEndpoints.ListTeamMemberships(id, 1, http, queries, 2, 10, "alpha", cancellation.Token);
        await queries.Received(1).ListReleaseTeamMemberships(id, 1,
            Arg.Is<ListRequest>(request => request.Search == Some("alpha") && request.Flipper.Index == 2),
            DeletionState.Active, cancellation.Token);
        await FanSubReleaseEditorEndpoints.ListChecklistItems(id, 1, http, queries, submissions,
            identity, authorization, completion, 2, 10,
            "proof", false, cancellation.Token);
        await queries.Received(1).ListReleaseChecklistItems(id, 1,
            Arg.Is<ListRequest>(request => request.Search == Some("proof") && request.Flipper.Index == 2),
            DeletionState.Active, cancellation.Token, Some(false));
        await FanSubReleaseCreditEndpoints.List(id, 1, http, queries, 2, 10, "alice", ReleaseCreditScope.Work);
        await queries.Received(1).ListReleaseCredits(id, 1,
            Arg.Is<ListRequest>(request => request.Search == Some("alice") && request.Flipper.Index == 2),
            DeletionState.Active, cancellation.Token, Some(ReleaseCreditScope.Work));
        Assert.IsType<BadRequest>(await FanSubReleaseEditorEndpoints.ListTeamMemberships(
            id, 1, http, queries, search: new string('x', 101)));
        Assert.IsType<BadRequest>(await FanSubReleaseEditorEndpoints.ListChecklistItems(
            id, 1, http, queries, submissions, identity, authorization, completion,
            search: new string('x', 101)));
        Assert.IsType<BadRequest>(await FanSubReleaseEditorEndpoints.ListTeamMemberships(
            id, 0, http, queries));
        Assert.IsType<BadRequest>(await FanSubReleaseEditorEndpoints.ListChecklistItems(
            id, 0, http, queries, submissions, identity, authorization, completion));
        Assert.IsType<BadRequest>(await FanSubReleaseCreditEndpoints.List(id, 1, http, queries, search: new string('x', 101)));
        Assert.IsType<BadRequest>(await FanSubReleaseCreditEndpoints.List(id, 0, http, queries));
        Assert.IsType<BadRequest>(await FanSubReleaseCreditEndpoints.List(id, 1, http, queries, scope: (ReleaseCreditScope)99));
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task TeamAccountListsForwardSearchStatusTeamAndPaging()
    {
        var queries = Substitute.For<IFanSubTeamMemberAccountLinkQueries>();
        var users = Substitute.For<IModuleUsers>();
        var page = new PagedResult<FanSubTeamMemberAccountLinkListing>(0, 2, 0, 3, None);
        queries.ListForTeamManagement(Arg.Any<Guid>(), Arg.Any<ListRequest>(), Arg.Any<CancellationToken>(),
            Arg.Any<Option<FanSubTeamMemberAccountLinkStatus>>()).Returns(page);
        queries.ListForModeration(Arg.Any<ListRequest>(), Arg.Any<Option<FanSubTeamMemberAccountLinkStatus>>(),
            Arg.Any<CancellationToken>(), Arg.Any<Option<Guid>>()).Returns(page);
        users.Find(Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
            .Returns(Array.Empty<IModuleUsers.Profile>());
        var teamId = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        var http = new DefaultHttpContext { RequestAborted = cancellation.Token };

        var response = await FanSubTeamMemberAccountLinkEndpoints.ListForTeam(teamId, http, queries, users, 2, 3, "  Alice  ",
            FanSubTeamMemberAccountLinkStatus.Approved);
        Assert.Equal(0, Assert.IsType<JsonHttpResult<TeamMemberAccountLinksResponse>>(response).Value!.Links.Total);
        await queries.Received(1).ListForTeamManagement(teamId,
            Arg.Is<ListRequest>(request => request.Flipper.Index == 2 && request.Flipper.Size == 3
                && request.Search == Some("Alice")), cancellation.Token, Some(FanSubTeamMemberAccountLinkStatus.Approved));
        response = await FanSubTeamMemberAccountLinkEndpoints.ListForModeration(http, queries, 2, 3,
            FanSubTeamMemberAccountLinkStatus.Pending, "  Team  ", teamId);
        Assert.Equal(0, Assert.IsType<JsonHttpResult<TeamMemberAccountLinksResponse>>(response).Value!.Links.Total);
        await queries.Received(1).ListForModeration(
            Arg.Is<ListRequest>(request => request.Flipper.Index == 2 && request.Flipper.Size == 3
                && request.Search == Some("Team")), Some(FanSubTeamMemberAccountLinkStatus.Pending),
            cancellation.Token, Some(teamId));
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task ListReleaseSubmissionsForwardsFiltersAndCancellation()
    {
        var queries = Substitute.For<IFanSubReleaseSubmissionQueries>();
        queries.List(Arg.Any<ListRequest>(), Arg.Any<Option<FanSubReleaseSubmissionStatus>>(),
                Arg.Any<CancellationToken>(), Arg.Any<Option<string>>())
            .Returns(new PagedResult<FanSubReleaseSubmissionListing>(0, 2, 0, 10, None));
        using var cancellation = new CancellationTokenSource();
        var http = new DefaultHttpContext();
        await FanSubReleaseSubmissionEndpoints.List(http, queries, 2, 10,
            FanSubReleaseSubmissionStatus.Pending, "  Team  ", " en-US ", cancellation.Token);
        await queries.Received(1).List(
            Arg.Is<ListRequest>(request => request.Flipper.Index == 2 && request.Flipper.Size == 10
                && request.Search == Some("Team")),
            Some(FanSubReleaseSubmissionStatus.Pending), cancellation.Token, Some("en-US"));
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task SubmitTeamRegistrationUsesTheSignedInAccountAndReturnsTheSubmittedProfileVersion()
    {
        var submitterId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var requestId = Guid.NewGuid();
        using var cancellation = new CancellationTokenSource();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(submitterId));
        var commands = Substitute.For<IFanSubTeamRegistrationCommands>();
        commands.Submit(
                Arg.Any<FanSubTeamDraft>(),
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(new FanSubTeamRegistrationSubmissionResult.Submitted(
                new VersionedKey<Guid>(teamId, 7),
                new VersionedKey<Guid>(requestId, 2)));
        var request = new SubmitTeamRegistrationRequest(
            "  Team name  ",
            "TEAM_1",
            ["Alice", "Bob"],
            "https://example.org/team",
            "  Team description  ");
        var http = new DefaultHttpContext();

        var result = await FanSubTeamRegistrationEndpoints.Submit(
            request,
            http,
            identity,
            commands,
            cancellation.Token);

        Assert.Equal(
            new TeamRegistrationSubmissionResponse(teamId, 7, requestId, 2),
            Assert.IsType<Ok<TeamRegistrationSubmissionResponse>>(result).Value);
        await commands.Received(1).Submit(
            Arg.Is<FanSubTeamDraft>(team =>
                team.FullName == request.FullName
                && team.ShortCode == request.ShortCode
                && team.Members.SequenceEqual(new[] { "Alice", "Bob" })
                && team.WebsiteUrl.Match(() => false, value => value == request.WebsiteUrl)
                && team.Description == request.Description
                && team.LogoId.Match(() => true, _ => false)),
            submitterId,
            cancellation.Token);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task SubmitTeamRegistrationRejectsRequestsWithoutAUserIdentity()
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(None);
        var commands = Substitute.For<IFanSubTeamRegistrationCommands>();

        var result = await FanSubTeamRegistrationEndpoints.Submit(
            new SubmitTeamRegistrationRequest("Team", "TEAM", [], null, "Description"),
            new DefaultHttpContext(),
            identity,
            commands,
            CancellationToken.None);

        Assert.Equal(StatusCodes.Status401Unauthorized, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.DidNotReceive().Submit(
            Arg.Any<FanSubTeamDraft>(),
            Arg.Any<Guid>(),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SubmitTeamRegistrationMapsConflictsAndParsesMemberStatuses(bool rejected)
    {
        var accountId = Guid.NewGuid();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(accountId));
        var commands = Substitute.For<IFanSubTeamRegistrationCommands>();
        commands.Submit(Arg.Any<FanSubTeamDraft>(), accountId, Arg.Any<CancellationToken>())
            .Returns(rejected
                ? new FanSubTeamRegistrationSubmissionResult.Rejected("invalid-team")
                : new FanSubTeamRegistrationSubmissionResult.Conflict());
        var members = JsonSerializer.Deserialize<JsonElement>(
            """[{"Name":"Alice","Status":"inactive"},{"name":"Bob","status":1},{"name":"Carol","status":"unknown"}]""");

        var result = Assert.IsType<Conflict<VersionedConflictResponse>>(
            await FanSubTeamRegistrationEndpoints.Submit(
                new SubmitTeamRegistrationRequest("Team", "TEAM", members, null, ""),
                new DefaultHttpContext(), identity, commands, default));
        Assert.Equal(rejected ? "invalid-team" : VersionedSaveResultExtensions.VersionConflictReason, result.Value!.Reason);
        await commands.Received(1).Submit(
            Arg.Is<FanSubTeamDraft>(team => team.Members.SequenceEqual(new[] { "Alice", "Bob", "Carol" })
                && team.MemberStatuses.HasValue && team.MemberStatuses.Value.SequenceEqual(new[] { FanSubTeamMemberStatus.Inactive,
                    FanSubTeamMemberStatus.Inactive, FanSubTeamMemberStatus.Active })),
            accountId, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[false]")]
    [InlineData("[{\"Name\":null}]")]
    [InlineData("[{\"name\":[]}]")]
    public async Task SubmitTeamRegistrationRejectsInvalidMemberShapes(string membersJson)
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var commands = Substitute.For<IFanSubTeamRegistrationCommands>();
        var request = new SubmitTeamRegistrationRequest(
            "Team",
            "TEAM",
            JsonSerializer.Deserialize<JsonElement>(membersJson),
            null,
            "Description");

        var result = Assert.IsType<ProblemHttpResult>(
            await FanSubTeamRegistrationEndpoints.Submit(
                request,
                new DefaultHttpContext(),
                identity,
                commands,
                CancellationToken.None));

        Assert.Equal(StatusCodes.Status400BadRequest, result.StatusCode);
        Assert.Contains("members", Assert.IsType<HttpValidationProblemDetails>(result.ProblemDetails).Errors.Keys);
        await commands.DidNotReceive().Submit(
            Arg.Any<FanSubTeamDraft>(),
            Arg.Any<Guid>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReviewTeamRegistrationRejectsRequestsWithoutAReviewerIdentity()
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(None);
        var commands = Substitute.For<IFanSubTeamRegistrationCommands>();

        var result = await FanSubTeamRegistrationEndpoints.Review(
            Guid.NewGuid(),
            new ReviewTeamRegistrationRequest(2, FanSubTeamRegistrationStatus.Approved, null),
            new DefaultHttpContext(),
            identity,
            commands);

        Assert.Equal(StatusCodes.Status401Unauthorized, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.DidNotReceive().Review(
            Arg.Any<Guid>(),
            Arg.Any<long>(),
            Arg.Any<Guid>(),
            Arg.Any<FanSubTeamRegistrationStatus>(),
            Arg.Any<Option<string>>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ReviewReleaseSubmissionForwardsTheReviewerAndDecision()
    {
        var reviewerId = Guid.NewGuid();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(reviewerId));
        var commands = Substitute.For<IFanSubReleaseSubmissionCommands>();
        commands.Review(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<Guid>(),
                Arg.Any<FanSubReleaseSubmissionStatus>(),
                Arg.Any<Option<string>>(),
                Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        var submissionId = Guid.NewGuid();
        var httpContext = new DefaultHttpContext();

        var result = await FanSubReleaseSubmissionEndpoints.Review(
            submissionId,
            new ReviewReleaseSubmissionRequest(5, FanSubReleaseSubmissionStatus.ChangesRequested, "  Clarify sources  "),
            httpContext,
            identity,
            commands);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).Review(
            submissionId,
            5,
            reviewerId,
            FanSubReleaseSubmissionStatus.ChangesRequested,
            Some("  Clarify sources  "),
            httpContext.RequestAborted);
        Assert.Equal("no-store", httpContext.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task SubmitReleaseUsesTheSignedInAccountRatherThanCallerSuppliedIdentity()
    {
        var accountId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var releaseId = Guid.NewGuid();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(accountId));
        var commands = Substitute.For<IFanSubReleaseSubmissionCommands>();
        commands.Submit(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<Guid>(),
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        var http = new DefaultHttpContext();

        var result = await FanSubReleaseEditorEndpoints.Submit(
            releaseId,
            new SubmitReleaseRequest(teamId, 8),
            http,
            identity,
            commands,
            http.RequestAborted);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).Submit(releaseId, 8, teamId, accountId, http.RequestAborted);

        identity.UserId(Arg.Any<HttpContext>()).Returns(None);
        var anonymous = await FanSubReleaseEditorEndpoints.Submit(
            releaseId,
            new SubmitReleaseRequest(teamId, 8),
            http,
            identity,
            commands,
            http.RequestAborted);
        Assert.Equal(StatusCodes.Status401Unauthorized, Assert.IsAssignableFrom<IStatusCodeHttpResult>(anonymous).StatusCode);
        await commands.Received(1).Submit(
            Arg.Any<Guid>(),
            Arg.Any<long>(),
            Arg.Any<Guid>(),
            Arg.Any<Guid>(),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CompleteReleaseUsesServerIdentityAndModerationPolicy(bool canModerate)
    {
        var accountId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var releaseId = Guid.NewGuid();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(accountId));
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Is<object?>(resource => resource == null),
                FanSubModuleNames.ReleaseSubmissionModerationGrant)
            .Returns(canModerate ? AuthorizationResult.Success() : AuthorizationResult.Failed());
        var commands = Substitute.For<IFanSubReleaseCompletionCommands>();
        commands.Complete(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<Guid>(), Arg.Any<Guid>(),
                Arg.Any<bool>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns((new VersionedSaveResult.Saved(new VersionedKey<Guid>(releaseId, 9)), canModerate));
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        options.Value.Returns(new FanSubConfiguration());
        var http = new DefaultHttpContext();

        var result = await FanSubReleaseEditorEndpoints.Complete(releaseId, new SubmitReleaseRequest(teamId, 8),
            http, identity, authorization, commands, options, http.RequestAborted);

        var response = Assert.IsType<Ok<CompleteReleaseResponse>>(result).Value;
        Assert.NotNull(response);
        Assert.Equal(canModerate, response.Published);
        await commands.Received(1).Complete(releaseId, 8, teamId, accountId, canModerate,
            checked((int)FanSubConfiguration.DefaultMaxPageImageBytes),
            FanSubConfiguration.DefaultMaxReleaseArchiveBytes, http.RequestAborted);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task CompleteReleaseRejectsAnonymousActor()
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(None);
        var commands = Substitute.For<IFanSubReleaseCompletionCommands>();
        var http = new DefaultHttpContext();
        var result = await FanSubReleaseEditorEndpoints.Complete(Guid.NewGuid(),
            new SubmitReleaseRequest(Guid.NewGuid(), 1), http, identity,
            Substitute.For<IAuthorizationService>(), commands,
            Substitute.For<IOptionsSnapshot<FanSubConfiguration>>(), CancellationToken.None);
        Assert.Equal(401, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.DidNotReceiveWithAnyArgs().Complete(
            default, default, default, default, default, default, default, default);
    }

    [Fact]
    public async Task ReorderRequiresObservedPageVersionsAndForwardsTheCompleteOrder()
    {
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        commands.Reorder(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<IReadOnlyList<ReleasePageOrderItem>>(),
                Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var http = new DefaultHttpContext();

        var result = await FanSubReleasePageEndpoints.Reorder(
            releaseId,
            http,
            new ReorderReleasePagesRequest(4, [new ReorderReleasePageRequest(pageId, 9)]),
            commands);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).Reorder(
            releaseId,
            4,
            Arg.Is<IReadOnlyList<ReleasePageOrderItem>>(pages =>
                pages.SequenceEqual(new[] { new ReleasePageOrderItem(pageId, 9) })),
            http.RequestAborted);

    }

    [Fact]
    public async Task LegacyReorderStillAcceptsThePageIdsPayload()
    {
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        commands.ReorderLegacy(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<IReadOnlyList<Guid>>(),
                Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(Guid.NewGuid(), 4)));
        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var http = new DefaultHttpContext();

        var result = await FanSubReleasePageEndpoints.ReorderLegacy(
            releaseId,
            http,
            new ReorderLegacyReleasePagesRequest(4, [pageId]),
            commands);

        Assert.Equal(StatusCodes.Status204NoContent, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).ReorderLegacy(
            releaseId,
            4,
            Arg.Is<IReadOnlyList<Guid>>(pages => pages.SequenceEqual(new[] { pageId })),
            http.RequestAborted);
    }

    [Fact]
    public async Task DraftPageDeletionForwardsTheObservedPageVersion()
    {
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        commands.DeleteDraftPage(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var http = new DefaultHttpContext();

        var result = await FanSubReleasePageEndpoints.DeleteDraftPage(
            releaseId,
            pageId,
            http,
            new ReleasePageDeleteRequest(4, 9),
            commands);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).DeleteDraftPage(releaseId, 4, pageId, 9, http.RequestAborted);
        Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.DeleteDraftPage(releaseId, pageId, http, null, commands));
        Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.DeleteDraftPage(releaseId, pageId, http, new(0, 9), commands));
        Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.DeleteDraftPage(releaseId, pageId, http, new(4, 0), commands));
        commands.DeleteDraftPage(releaseId, 4, pageId, 9, http.RequestAborted)
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(pageId, 9)));
        Assert.IsType<NoContent>(await FanSubReleasePageEndpoints.DeleteDraftPage(releaseId, pageId, http, new(4, 9), commands));
    }

    [Fact]
    public async Task DraftPageObservedDeletionForwardsTheLifecycleToken()
    {
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        commands.DeleteDraftPageObserved(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var http = new DefaultHttpContext();

        var result = await FanSubReleasePageEndpoints.DeleteDraftPageObserved(
            releaseId,
            pageId,
            http,
            new ReleasePageObservedLifecycleRequest(4, 9, 12),
            commands);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).DeleteDraftPageObserved(releaseId, 4, pageId, 9, 12, http.RequestAborted);
    }

    [Fact]
    public async Task LegacyDraftPageDeletionStillAcceptsTheReleaseVersionOnlyPayload()
    {
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        commands.DeleteDraftPageLegacy(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Saved(new VersionedKey<Guid>(Guid.NewGuid(), 1)));
        var releaseId = Guid.NewGuid();
        var pageId = Guid.NewGuid();
        var http = new DefaultHttpContext();

        var result = await FanSubReleasePageEndpoints.DeleteDraftPageLegacy(
            releaseId,
            pageId,
            http,
            new ReleasePageLegacyDeleteRequest(4),
            commands);

        Assert.Equal(StatusCodes.Status204NoContent, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).DeleteDraftPageLegacy(releaseId, 4, pageId, http.RequestAborted);
    }

    [Fact]
    public async Task PublishMapsArchiveSizeRejectionsToPayloadTooLarge()
    {
        var commands = Substitute.For<IFanSubReleaseCompletionCommands>();
        commands.PublishSubmitted(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<Guid>(),
                Arg.Any<bool>(),
                Arg.Any<int>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Rejected(FanSubRejections.ReleaseArchiveTooLarge));
        var configuration = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        configuration.Value.Returns(new FanSubConfiguration { MaxReleaseArchiveBytes = 4096 });
        var releaseId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(accountId));
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Is<object?>(resource => resource == null),
                FanSubModuleNames.ReleaseSubmissionModerationGrant)
            .Returns(AuthorizationResult.Success());

        var result = await FanSubReleaseEndpoints.Publish(
            releaseId,
            new PublishReleaseRequest(5),
            new DefaultHttpContext(),
            identity,
            authorization,
            commands,
            configuration,
            CancellationToken.None);

        Assert.Equal(
            StatusCodes.Status413PayloadTooLarge,
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).PublishSubmitted(
            releaseId,
            5,
            accountId,
            true,
            checked((int)FanSubConfiguration.DefaultMaxPageImageBytes),
            4096,
            CancellationToken.None);
    }

    [Theory]
    [InlineData(FanSubRejections.ReleaseDeliveryTooLarge)]
    [InlineData(FanSubRejections.ReleasePageTooLarge)]
    [InlineData("other-rejection")]
    public async Task PublishMapsOtherRejectionsWithoutInventingAnAccount(string reason)
    {
        var commands = Substitute.For<IFanSubReleaseCompletionCommands>();
        commands.PublishSubmitted(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<Guid>(), Arg.Any<bool>(),
                Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Rejected(reason));
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(None);
        var authorization = Substitute.For<IAuthorizationService>();
        var configuration = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        configuration.Value.Returns(new FanSubConfiguration { MaxPageImageBytes = 512, MaxReleaseArchiveBytes = 4096 });
        var id = Guid.NewGuid();
        var http = new DefaultHttpContext();

        var result = await FanSubReleaseEndpoints.Publish(
            id, new PublishReleaseRequest(4), http, identity, authorization, commands, configuration, default);

        Assert.Equal(reason == "other-rejection" ? 409 : 413,
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).PublishSubmitted(id, 4, Guid.Empty, false, 512, 4096, default);
        await authorization.DidNotReceive().AuthorizeAsync(
            Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), Arg.Any<string>());
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task RequestTeamAccountLinkTargetsTheSignedInAccount()
    {
        var accountId = Guid.NewGuid();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(accountId));
        var commands = Substitute.For<IFanSubTeamMemberAccountLinkCommands>();
        commands.RequestLink(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<int>(),
                Arg.Any<Guid>(),
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        var teamId = Guid.NewGuid();
        var httpContext = new DefaultHttpContext();

        var result = await FanSubTeamMemberAccountLinkEndpoints.Request(
            teamId,
            new RequestTeamMemberAccountLinkRequest(4, 1),
            httpContext,
            identity,
            commands);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).RequestLink(
            teamId,
            4,
            1,
            accountId,
            accountId,
            httpContext.RequestAborted);
        Assert.Equal("no-store", httpContext.Response.Headers.CacheControl);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Needs correction")]
    public async Task TeamAccountLinkRemovalAndReviewRequireIdentityAndForwardVersions(string? note)
    {
        var linkId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var http = new DefaultHttpContext();
        var identity = Substitute.For<IModuleIdentity>();
        var commands = Substitute.For<IFanSubTeamMemberAccountLinkCommands>();
        var removal = new RemoveTeamMemberAccountLinkRequest(3);
        var review = new ReviewTeamMemberAccountLinkRequest(4, FanSubTeamMemberAccountLinkDecision.Reject, note);
        identity.UserId(http).Returns(None);
        Assert.IsType<UnauthorizedHttpResult>(await FanSubTeamMemberAccountLinkEndpoints.RequestRemoval(
            linkId, removal, http, identity, commands));
        Assert.IsType<UnauthorizedHttpResult>(await FanSubTeamMemberAccountLinkEndpoints.Review(
            linkId, review, http, identity, commands));
        await commands.DidNotReceiveWithAnyArgs().RequestRemoval(default, default, default, default);
        await commands.DidNotReceiveWithAnyArgs().Review(default, default, default, default, default, default);

        identity.UserId(http).Returns(Some(accountId));
        commands.RequestRemoval(linkId, 3, accountId, http.RequestAborted)
            .Returns(new VersionedSaveResult.VersionConflict());
        commands.Review(linkId, 4, accountId, review.Decision, note.ToOption(), http.RequestAborted)
            .Returns(new VersionedSaveResult.VersionConflict());
        Assert.IsType<Conflict<VersionedConflictResponse>>(await FanSubTeamMemberAccountLinkEndpoints.RequestRemoval(
            linkId, removal, http, identity, commands));
        Assert.IsType<Conflict<VersionedConflictResponse>>(await FanSubTeamMemberAccountLinkEndpoints.Review(
            linkId, review, http, identity, commands));
        await commands.Received(1).RequestRemoval(linkId, 3, accountId, http.RequestAborted);
        await commands.Received(1).Review(linkId, 4, accountId, review.Decision, note.ToOption(), http.RequestAborted);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task DirectTeamAccountAssignmentUsesTheManagerIdentityAndChecksTheAccount()
    {
        var managerId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(managerId));
        var users = Substitute.For<IModuleUsers>();
        users.Find(
                Arg.Any<IReadOnlyCollection<Guid>>(),
                Arg.Any<CancellationToken>())
            .Returns(new[] { new IModuleUsers.Profile(accountId, "Public label", None) });
        var commands = Substitute.For<IFanSubTeamMemberAccountLinkCommands>();
        commands.AssignDirect(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<int>(),
                Arg.Any<Guid>(),
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        var httpContext = new DefaultHttpContext();

        var result = await FanSubTeamMemberAccountLinkEndpoints.AssignDirect(
            teamId,
            new AssignTeamMemberAccountLinkRequest
            {
                TeamVersion = 4,
                MemberIndex = 2,
                AccountId = accountId
            },
            httpContext,
            identity,
            users,
            commands);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await users.Received(1).Find(
            Arg.Is<IReadOnlyCollection<Guid>>(ids => ids.SequenceEqual(new[] { accountId })),
            httpContext.RequestAborted);
        await commands.Received(1).AssignDirect(
            teamId,
            4,
            2,
            accountId,
            managerId,
            httpContext.RequestAborted);
        Assert.Equal("no-store", httpContext.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task DirectTeamAccountAssignmentRejectsMissingIdentityAndUnknownAccounts()
    {
        var teamId = Guid.NewGuid();
        var accountId = Guid.NewGuid();
        var request = new AssignTeamMemberAccountLinkRequest { TeamVersion = 4, MemberIndex = 2, AccountId = accountId };
        var http = new DefaultHttpContext();
        var identity = Substitute.For<IModuleIdentity>();
        var users = Substitute.For<IModuleUsers>();
        var commands = Substitute.For<IFanSubTeamMemberAccountLinkCommands>();

        identity.UserId(http).Returns(None);
        Assert.IsType<UnauthorizedHttpResult>(await FanSubTeamMemberAccountLinkEndpoints.AssignDirect(
            teamId, request, http, identity, users, commands));
        await users.DidNotReceiveWithAnyArgs().Find(default!, default);

        identity.UserId(http).Returns(Some(Guid.NewGuid()));
        Assert.IsType<BadRequest>(await FanSubTeamMemberAccountLinkEndpoints.AssignDirect(
            teamId, request with { AccountId = Guid.Empty }, http, identity, users, commands));
        await users.DidNotReceiveWithAnyArgs().Find(default!, default);

        users.Find(Arg.Any<IReadOnlyCollection<Guid>>(), http.RequestAborted)
            .Returns([new IModuleUsers.Profile(Guid.NewGuid(), "Other account", None)]);
        Assert.IsType<NotFound>(await FanSubTeamMemberAccountLinkEndpoints.AssignDirect(
            teamId, request, http, identity, users, commands));
        await commands.DidNotReceiveWithAnyArgs().AssignDirect(default, default, default, default, default, default);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task TeamAccountSearchReturnsOnlyPublicLabelsAndTrimsTheQuery()
    {
        var accountId = Guid.NewGuid();
        var users = Substitute.For<IModuleUsers>();
        users.SearchPublicLabels("alex", 20, Arg.Any<CancellationToken>())
            .Returns(new[] { new IModuleUsers.PublicAccountLabel(accountId, "Public label") });
        var httpContext = new DefaultHttpContext();

        var result = await FanSubTeamMemberAccountLinkEndpoints.SearchAccounts(
            httpContext,
            users,
            "  alex  ");

        var response = Assert.IsType<TeamAccountChoicesResponse>(
            Assert.IsType<JsonHttpResult<TeamAccountChoicesResponse>>(result).Value);
        Assert.Equal(new TeamAccountChoiceResponse(accountId, "Public label"), Assert.Single(response.Accounts));
        await users.Received(1).SearchPublicLabels("alex", 20, httpContext.RequestAborted);
        Assert.Equal("no-store", httpContext.Response.Headers.CacheControl);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("x")]
    [InlineData("xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx")]
    public async Task TeamAccountSearchRejectsMissingOrOutOfRangeQueries(string? query)
    {
        var users = Substitute.For<IModuleUsers>();
        var http = new DefaultHttpContext();
        Assert.IsType<BadRequest>(await FanSubTeamMemberAccountLinkEndpoints.SearchAccounts(http, users, query));
        await users.DidNotReceiveWithAnyArgs().SearchPublicLabels(default!, default, default);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task DirectTeamAccountRemovalUsesTheManagerIdentityAndExpectedVersions()
    {
        var managerId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var linkId = Guid.NewGuid();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(managerId));
        var commands = Substitute.For<IFanSubTeamMemberAccountLinkCommands>();
        commands.RemoveDirect(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<Guid>(),
                Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        var httpContext = new DefaultHttpContext();

        var result = await FanSubTeamMemberAccountLinkEndpoints.RemoveDirect(
            teamId,
            linkId,
            new RemoveManagedTeamMemberAccountLinkRequest { TeamVersion = 5, ExpectedVersion = 3 },
            httpContext,
            identity,
            commands);

        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).RemoveDirect(
            teamId,
            5,
            linkId,
            3,
            managerId,
            httpContext.RequestAborted);
        Assert.Equal("no-store", httpContext.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task ImportZipValidatesRequestAndMapsImportFailures()
    {
        var identity = Substitute.For<IModuleIdentity>();
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        options.Value.Returns(new FanSubConfiguration { MaxReleaseImportBytes = 1024 });
        var teamId = Guid.NewGuid();
        var releaseId = Guid.NewGuid();
        var http = new DefaultHttpContext();
        Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.ImportZip(teamId, releaseId, http, 0, identity, commands, options));
        http.Request.ContentLength = 1025;
        Assert.Equal(413, Assert.IsType<JsonHttpResult<ReleasePageImportLimitResponse>>(
            await FanSubReleasePageEndpoints.ImportZip(teamId, releaseId, http, 1, identity, commands, options)).StatusCode);
        http.Request.ContentLength = null;
        identity.UserId(http).Returns(None);
        Assert.IsType<UnauthorizedHttpResult>(await FanSubReleasePageEndpoints.ImportZip(teamId, releaseId, http, 1, identity, commands, options));
        identity.UserId(http).Returns(Some(Guid.NewGuid()));
        var feature = Substitute.For<IHttpMaxRequestBodySizeFeature>();
        http.Features.Set(feature);
        http.Request.Body = new MemoryStream(new byte[1025]);
        Assert.Equal(413, Assert.IsType<JsonHttpResult<ReleasePageImportLimitResponse>>(
            await FanSubReleasePageEndpoints.ImportZip(teamId, releaseId, http, 1, identity, commands, options)).StatusCode);
        Assert.Equal(1024, feature.MaxRequestBodySize);
        http.Request.Body = new MemoryStream();
        Assert.IsType<BadRequest>(await FanSubReleasePageEndpoints.ImportZip(teamId, releaseId, http, 1, identity, commands, options));
        commands.Import(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<Guid>(), Arg.Any<Guid>(),
                Arg.Any<IReadOnlyList<ReleasePageImportFile>>(), Arg.Any<long>(), Arg.Any<long>(),
                Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new ReleasePageImportResult.Failed(new VersionedSaveResult.Rejected(FanSubRejections.InvalidReleasePageImage)),
                new ReleasePageImportResult.Failed(new VersionedSaveResult.VersionConflict()));
        http.Request.Body = new MemoryStream(CreateZip(("01.png", TestImages.Png(4, 4))));
        Assert.Equal(415, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubReleasePageEndpoints.ImportZip(teamId, releaseId, http, 1, identity, commands, options)).StatusCode);
        http.Request.Body.Position = 0;
        Assert.IsType<Conflict<VersionedConflictResponse>>(
            await FanSubReleasePageEndpoints.ImportZip(teamId, releaseId, http, 1, identity, commands, options));
    }

    [Fact]
    public async Task ImportZipStreamsAndForwardsOrderedSupportedImages()
    {
        var accountId = Guid.NewGuid();
        var teamId = Guid.NewGuid();
        var releaseId = Guid.NewGuid();
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(accountId));
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        commands.Import(
                Arg.Any<Guid>(),
                Arg.Any<long>(),
                Arg.Any<Guid>(),
                Arg.Any<Guid>(),
                Arg.Any<IReadOnlyList<ReleasePageImportFile>>(),
                Arg.Any<long>(),
                Arg.Any<long>(),
                Arg.Any<int>(),
                Arg.Any<long>(),
                Arg.Any<CancellationToken>())
            .Returns(new ReleasePageImportResult.Saved([]));
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        options.Value.Returns(new FanSubConfiguration());
        var archiveBytes = CreateZip(
            ("pages/02.png", TestImages.Png(16, 16)),
            ("pages/01.png", TestImages.Png(24, 24)));
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Body = new MemoryStream(archiveBytes);
        httpContext.Request.ContentLength = archiveBytes.Length;

        var result = await FanSubReleasePageEndpoints.ImportZip(
            teamId,
            releaseId,
            httpContext,
            3,
            identity,
            commands,
            options);

        Assert.Equal(StatusCodes.Status201Created, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).Import(
            releaseId,
            3,
            teamId,
            accountId,
            Arg.Is<IReadOnlyList<ReleasePageImportFile>>(pages =>
                pages.Select(page => page.FileName).SequenceEqual(new[] { "02.png", "01.png" })
                && pages[0].Content.SequenceEqual(TestImages.Png(16, 16))),
            FanSubConfiguration.DefaultMaxPageImageBytes,
            FanSubConfiguration.DefaultMaxReleaseImportExpandedBytes,
            FanSubConfiguration.DefaultMaxReleaseImportPages,
            FanSubConfiguration.DefaultMaxDecodedPagePixels,
            httpContext.RequestAborted);
        Assert.Equal("no-store", httpContext.Response.Headers.CacheControl);
    }

    [Fact]
    public async Task ImportZipRejectsNonPictureEntries()
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        options.Value.Returns(new FanSubConfiguration());
        var archiveBytes = CreateZip(("readme.txt", "not a picture"u8.ToArray()));
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Body = new MemoryStream(archiveBytes);
        httpContext.Request.ContentLength = archiveBytes.Length;

        var result = await FanSubReleasePageEndpoints.ImportZip(
            Guid.NewGuid(),
            Guid.NewGuid(),
            httpContext,
            1,
            identity,
            commands,
            options);

        Assert.Equal(StatusCodes.Status415UnsupportedMediaType, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.DidNotReceive().Import(
            Arg.Any<Guid>(),
            Arg.Any<long>(),
            Arg.Any<Guid>(),
            Arg.Any<Guid>(),
            Arg.Any<IReadOnlyList<ReleasePageImportFile>>(),
            Arg.Any<long>(),
            Arg.Any<long>(),
            Arg.Any<int>(),
            Arg.Any<long>(),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ImportZipEnforcesTheConfiguredEntryLimit()
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        options.Value.Returns(new FanSubConfiguration { MaxReleaseImportPages = 1 });
        var archiveBytes = CreateZip(
            ("01.png", TestImages.Png(16, 16)),
            ("02.png", TestImages.Png(24, 24)));
        var httpContext = new DefaultHttpContext();
        httpContext.Request.Body = new MemoryStream(archiveBytes);
        httpContext.Request.ContentLength = archiveBytes.Length;

        var result = await FanSubReleasePageEndpoints.ImportZip(
            Guid.NewGuid(),
            Guid.NewGuid(),
            httpContext,
            1,
            identity,
            commands,
            options);

        Assert.Equal(StatusCodes.Status413PayloadTooLarge, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.DidNotReceive().Import(
            Arg.Any<Guid>(),
            Arg.Any<long>(),
            Arg.Any<Guid>(),
            Arg.Any<Guid>(),
            Arg.Any<IReadOnlyList<ReleasePageImportFile>>(),
            Arg.Any<long>(),
            Arg.Any<long>(),
            Arg.Any<int>(),
            Arg.Any<long>(),
            Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(0, 1, 413)]
    [InlineData(0, 2, 400)]
    [InlineData(3, 3, 400)]
    public async Task ImportZipRejectsFalseCentralDirectoryEntryCounts(ushort reportedCount, int maximumPages, int status)
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        options.Value.Returns(new FanSubConfiguration { MaxReleaseImportPages = maximumPages });
        var bytes = CreateZip(("01.png", TestImages.Png(4, 4)), ("02.png", TestImages.Png(4, 4)));
        var end = bytes.Length - 22;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(end + 8, 2), reportedCount);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(end + 10, 2), reportedCount);
        var http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream(bytes);

        var result = await FanSubReleasePageEndpoints.ImportZip(
            Guid.NewGuid(), Guid.NewGuid(), http, 1, identity, commands, options);

        Assert.Equal(status, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.DidNotReceiveWithAnyArgs().Import(default, default, default, default, default!, default, default, default, default, default);
    }

    [Theory]
    [InlineData("page.jpg")]
    [InlineData("page.JPEG")]
    public async Task ImportZipAcceptsJpegExtensionsCaseInsensitively(string fileName)
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        commands.Import(default, default, default, default, default!, default, default, default, default, default)
            .ReturnsForAnyArgs(new ReleasePageImportResult.Saved([]));
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        options.Value.Returns(new FanSubConfiguration());
        var image = TestImages.Jpeg(4, 4);
        var http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream(CreateZip((fileName, image)));

        var result = await FanSubReleasePageEndpoints.ImportZip(
            Guid.NewGuid(), Guid.NewGuid(), http, 1, identity, commands, options);

        Assert.Equal(201, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.Received(1).Import(Arg.Any<Guid>(), 1, Arg.Any<Guid>(), Arg.Any<Guid>(),
            Arg.Is<IReadOnlyList<ReleasePageImportFile>>(pages =>
                pages.Count == 1 && pages[0].FileName == fileName && pages[0].Content.SequenceEqual(image)),
            Arg.Any<long>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), http.RequestAborted);
    }

    [Fact]
    public async Task ImportZipRejectsUnsupportedCompressionWithoutImportingPages()
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        options.Value.Returns(new FanSubConfiguration());
        var bytes = CreateZip(("page.png", TestImages.Png(4, 4)));
        var end = bytes.Length - 22;
        var centralDirectory = (int)BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(end + 16, 4));
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8, 2), 99);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(centralDirectory + 10, 2), 99);
        var http = new DefaultHttpContext();
        http.Request.Body = new MemoryStream(bytes);

        var result = await FanSubReleasePageEndpoints.ImportZip(
            Guid.NewGuid(), Guid.NewGuid(), http, 1, identity, commands, options);

        Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        await commands.DidNotReceiveWithAnyArgs().Import(default, default, default, default, default!, default, default, default, default, default);
    }

    [Fact]
    public async Task ImportZipRejectsMalformedArchiveAndDuplicateNames()
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        options.Value.Returns(new FanSubConfiguration());

        var malformed = new DefaultHttpContext();
        malformed.Request.Body = new MemoryStream([1, 2, 3, 4]);
        malformed.Request.ContentLength = 4;
        var malformedCommands = Substitute.For<IFanSubReleasePageCommands>();
        Assert.Equal(StatusCodes.Status400BadRequest,
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(
                await FanSubReleasePageEndpoints.ImportZip(
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    malformed,
                    1,
                    identity,
                    malformedCommands,
                    options)).StatusCode);

        var duplicate = new DefaultHttpContext();
        duplicate.Request.Body = new MemoryStream(CreateZip(
            ("01.png", TestImages.Png(16, 16)),
            ("01.png", TestImages.Png(24, 24))));
        duplicate.Request.ContentLength = duplicate.Request.Body.Length;
        var duplicateCommands = Substitute.For<IFanSubReleasePageCommands>();
        Assert.Equal(StatusCodes.Status400BadRequest,
            Assert.IsAssignableFrom<IStatusCodeHttpResult>(
                await FanSubReleasePageEndpoints.ImportZip(
                    Guid.NewGuid(),
                    Guid.NewGuid(),
                    duplicate,
                    1,
                    identity,
                    duplicateCommands,
                    options)).StatusCode);
    }

    [Fact]
    public async Task ImportZipRejectsInvalidCentralDirectories()
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        options.Value.Returns(new FanSubConfiguration());
        var valid = CreateZip(("01.png", TestImages.Png(4, 4)));
        var end = valid.Length - 22;
        var directory = (int)BinaryPrimitives.ReadUInt32LittleEndian(valid.AsSpan(end + 16, 4));
        var invalid = new List<byte[]> { new byte[22] };
        void Change(Action<byte[]> mutate)
        {
            var bytes = (byte[])valid.Clone();
            mutate(bytes);
            invalid.Add(bytes);
        }
        Change(bytes => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(end + 4, 2), 1));
        Change(bytes => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(end + 6, 2), 1));
        Change(bytes => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(end + 8, 2), 0));
        Change(bytes => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(end + 12, 4), uint.MaxValue));
        Change(bytes => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(end + 16, 4), uint.MaxValue));
        Change(bytes => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(end + 16, 4), (uint)end));
        Change(bytes => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(directory, 4), 0));
        Change(bytes => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(directory + 28, 2), ushort.MaxValue));
        Change(bytes => BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(end + 10, 2), 2));
        Change(bytes => BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(end + 12, 4), 1));
        foreach (var bytes in invalid)
        {
            var http = new DefaultHttpContext();
            http.Request.Body = new MemoryStream(bytes);
            var result = await FanSubReleasePageEndpoints.ImportZip(Guid.NewGuid(), Guid.NewGuid(), http, 1, identity, commands, options);
            Assert.Equal(400, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        }
        await commands.DidNotReceiveWithAnyArgs().Import(default, default, default, default, default!, default, default, default, default, default);
    }

    [Fact]
    public async Task ImportZipChecksExpandedSizeAndImageTypes()
    {
        var identity = Substitute.For<IModuleIdentity>();
        identity.UserId(Arg.Any<HttpContext>()).Returns(Some(Guid.NewGuid()));
        var commands = Substitute.For<IFanSubReleasePageCommands>();
        var options = Substitute.For<IOptionsSnapshot<FanSubConfiguration>>();
        var image = TestImages.Png(4, 4);
        var cases = new (byte[] Archive, FanSubConfiguration Limits, int Status)[]
        {
            (CreateZip(), new(), 400),
            (CreateZip(("folder/", [])), new(), 400),
            (CreateZip(("empty.png", [])), new(), 415),
            (CreateZip(("wrong.jpg", image)), new(), 415),
            (CreateZip(("wrong.gif", image)), new(), 415),
            (CreateZip(("wrong.webp", image)), new(), 415),
            (CreateZip(("page.png", image)), new() { MaxPageImageBytes = image.Length - 1 }, 413),
            (CreateZip(("page.png", image)), new() { MaxReleaseImportExpandedBytes = image.Length - 1 }, 413),
        };
        foreach (var (archive, limits, status) in cases)
        {
            options.Value.Returns(limits);
            var http = new DefaultHttpContext();
            http.Request.Body = new MemoryStream(archive);
            var result = await FanSubReleasePageEndpoints.ImportZip(Guid.NewGuid(), Guid.NewGuid(), http, 1, identity, commands, options);
            Assert.Equal(status, Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        }
        await commands.DidNotReceiveWithAnyArgs().Import(default, default, default, default, default!, default, default, default, default, default);
    }

    private static byte[] CreateZip(params (string Name, byte[] Content)[] files)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in files)
            {
                var entry = archive.CreateEntry(name);
                using var entryStream = entry.Open();
                entryStream.Write(content);
            }
        }
        return buffer.ToArray();
    }
}
