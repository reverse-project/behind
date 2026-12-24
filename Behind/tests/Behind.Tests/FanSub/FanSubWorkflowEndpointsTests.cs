using System.IO.Compression;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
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
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using NSubstitute;
using System.Security.Claims;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubWorkflowEndpointsTests
{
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
        Assert.IsType<BadRequest>(await FanSubReleaseCreditEndpoints.List(id, 1, http, queries, search: new string('x', 101)));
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
