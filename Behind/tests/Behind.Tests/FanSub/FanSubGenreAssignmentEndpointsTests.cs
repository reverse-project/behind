using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Claims;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.ContentLinks;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Commands;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.WebApi;
using Behind.FanSub.WebApi.Endpoints;
using Json.Schema;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubGenreAssignmentEndpointsTests
{
    [Fact]
    public async Task ManagedGenreListIncludesTheObservedLifecycleSnapshot()
    {
        var genre = new GenreListing(Guid.NewGuid(), 7, "Adventure", false, 4);
        var queries = Substitute.For<IFanSubGenreQueries>();
        queries.ListGenres(
                Arg.Any<ListRequest>(), DeletionState.Active, Arg.Any<CancellationToken>(), true)
            .Returns(new PagedResult<GenreListing>(1, 2, 1, 10,
                Some<IEnumerable<GenreListing>>([genre])));
        using var cancellation = new CancellationTokenSource();
        var http = new DefaultHttpContext { RequestAborted = cancellation.Token };

        var response = Assert.IsType<JsonHttpResult<ManagedGenresResponse>>(
            await FanSubGenreEndpoints.Manage(
                http, queries, Substitute.For<IAuthorizationService>(), page: 2, search: "  vent  ")).Value!;

        Assert.Equal("no-store", http.Response.Headers.CacheControl);
        Assert.Equal(new ManagedGenreResponse(genre.Id, 7, "Adventure", false, 4),
            Assert.Single(response.Genres.Items));
        AssertSchema("managedGenresResponse", response);
        AssertSchema("lifecycleRequest", new VersionedLifecycleRequest(7, 4));
        AssertSchema("lifecycleSnapshot", new VersionedLifecycleSnapshot(7, false, 4));
        await queries.Received(1).ListGenres(
            Arg.Is<ListRequest>(request => request.Flipper.Index == 2 && request.Search == Some("vent")),
            DeletionState.Active, cancellation.Token, true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DirectAssignmentsForwardOwnerPaginationAndCancellationAndMapResponse(bool property)
    {
        var ownerId = Guid.NewGuid();
        var genreId = Guid.NewGuid();
        var assignment = new GenreAssignmentListing(Guid.NewGuid(), 7, ownerId, genreId, "Adventure", false);
        var page = new PagedResult<GenreAssignmentListing>(131, 2, 2, 100,
            Some<IEnumerable<GenreAssignmentListing>>([assignment]));
        var queries = Substitute.For<IFanSubGenreQueries>();
        queries.ListIntellectualPropertyAssignments(
                Arg.Any<Guid>(), Arg.Any<ListRequest>(), Arg.Any<DeletionState>(), Arg.Any<CancellationToken>(), Arg.Any<bool>())
            .Returns(page);
        queries.ListWorkAssignments(
                Arg.Any<Guid>(), Arg.Any<ListRequest>(), Arg.Any<DeletionState>(), Arg.Any<CancellationToken>(), Arg.Any<bool>())
            .Returns(page);
        using var cancellation = new CancellationTokenSource();
        var http = new DefaultHttpContext { RequestAborted = cancellation.Token };

        var result = property
            ? await FanSubGenreEndpoints.ListPropertyAssignments(ownerId, http, queries, Substitute.For<IAuthorizationService>(), 2, 1000, "  vent  ", " a ")
            : await FanSubGenreEndpoints.ListWorkAssignments(ownerId, http, queries, Substitute.For<IAuthorizationService>(), 2, 1000, "  vent  ", " a ");

        var response = Assert.IsType<JsonHttpResult<GenreAssignmentsResponse>>(result).Value!;
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
        Assert.Equal(131, response.Items.Total);
        Assert.Equal(2, response.Items.Page);
        Assert.Equal(2, response.Items.PageCount);
        Assert.Equal(100, response.Items.PageSize);
        Assert.Equal(new GenreAssignmentResponse(assignment.Id, 7, ownerId, genreId, "Adventure", false),
            Assert.Single(response.Items.Items));
        AssertSchema("assignmentListResponse", response);
        if (property)
        {
            await queries.Received(1).ListIntellectualPropertyAssignments(ownerId,
                Arg.Is<ListRequest>(request => request.Flipper.Index == 2 && request.Flipper.Size == 100
                    && request.Search == Some("vent") && request.Letter == Some("A")),
                DeletionState.Active, cancellation.Token, true);
            await queries.DidNotReceive().ListWorkAssignments(
                Arg.Any<Guid>(), Arg.Any<ListRequest>(), Arg.Any<DeletionState>(), Arg.Any<CancellationToken>(), Arg.Any<bool>());
        }
        else
        {
            await queries.Received(1).ListWorkAssignments(ownerId,
                Arg.Is<ListRequest>(request => request.Flipper.Index == 2 && request.Flipper.Size == 100
                    && request.Search == Some("vent") && request.Letter == Some("A")),
                DeletionState.Active, cancellation.Token, true);
            await queries.DidNotReceive().ListIntellectualPropertyAssignments(
                Arg.Any<Guid>(), Arg.Any<ListRequest>(), Arg.Any<DeletionState>(), Arg.Any<CancellationToken>(), Arg.Any<bool>());
        }
        await queries.DidNotReceive().ListEffectiveWorkGenres(
            Arg.Any<Guid>(), Arg.Any<ListRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task EffectiveWorkGenresUseEffectiveQueryAndMapItsPage()
    {
        var workId = Guid.NewGuid();
        var genre = new GenreListing(Guid.NewGuid(), 3, "Inherited", false);
        var queries = Substitute.For<IFanSubGenreQueries>();
        queries.ListEffectiveWorkGenres(Arg.Any<Guid>(), Arg.Any<ListRequest>(), Arg.Any<CancellationToken>())
            .Returns(new PagedResult<GenreListing>(21, 3, 5, 5, Some<IEnumerable<GenreListing>>([genre])));
        using var cancellation = new CancellationTokenSource();
        var http = new DefaultHttpContext { RequestAborted = cancellation.Token };

        var response = Assert.IsType<JsonHttpResult<GenresResponse>>(
            await FanSubGenreEndpoints.ListEffectiveWorkGenres(workId, http, queries, 3, 5, "  herit ", "#")).Value!;

        Assert.Equal("no-store", http.Response.Headers.CacheControl);
        Assert.Equal(21, response.Genres.Total);
        Assert.Equal(3, response.Genres.Page);
        Assert.Equal(5, response.Genres.PageCount);
        Assert.Equal(5, response.Genres.PageSize);
        Assert.Equal(new GenreResponse(genre.Id, 3, "Inherited", false), Assert.Single(response.Genres.Items));
        AssertSchema("effectiveGenresResponse", response);
        await queries.Received(1).ListEffectiveWorkGenres(workId,
            Arg.Is<ListRequest>(request => request.Flipper.Index == 3 && request.Flipper.Size == 5
                && request.Search == Some("herit") && request.Letter == Some("#")), cancellation.Token);
        await queries.DidNotReceive().ListWorkAssignments(
            Arg.Any<Guid>(), Arg.Any<ListRequest>(), Arg.Any<DeletionState>(), Arg.Any<CancellationToken>(), Arg.Any<bool>());
        await queries.DidNotReceive().ListIntellectualPropertyAssignments(
            Arg.Any<Guid>(), Arg.Any<ListRequest>(), Arg.Any<DeletionState>(), Arg.Any<CancellationToken>(), Arg.Any<bool>());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task InvalidLetterIsRejectedWithoutQuerying(int route)
    {
        var queries = Substitute.For<IFanSubGenreQueries>();
        var http = new DefaultHttpContext();
        var id = Guid.NewGuid();
        var result = route switch
        {
            0 => await FanSubGenreEndpoints.ListPropertyAssignments(id, http, queries, Substitute.For<IAuthorizationService>(), letter: "AB"),
            1 => await FanSubGenreEndpoints.ListWorkAssignments(id, http, queries, Substitute.For<IAuthorizationService>(), letter: "AB"),
            _ => await FanSubGenreEndpoints.ListEffectiveWorkGenres(id, http, queries, letter: "AB")
        };
        Assert.IsType<BadRequest>(result);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
        await queries.DidNotReceive().ListIntellectualPropertyAssignments(
            Arg.Any<Guid>(), Arg.Any<ListRequest>(), Arg.Any<DeletionState>(), Arg.Any<CancellationToken>(), Arg.Any<bool>());
        await queries.DidNotReceive().ListWorkAssignments(
            Arg.Any<Guid>(), Arg.Any<ListRequest>(), Arg.Any<DeletionState>(), Arg.Any<CancellationToken>(), Arg.Any<bool>());
        await queries.DidNotReceive().ListEffectiveWorkGenres(
            Arg.Any<Guid>(), Arg.Any<ListRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SearchIsLimitedAndBlankFiltersAreIgnored()
    {
        var queries = Substitute.For<IFanSubGenreQueries>();
        queries.ListWorkAssignments(Arg.Any<Guid>(), Arg.Any<ListRequest>(), Arg.Any<DeletionState>(),
                Arg.Any<CancellationToken>(), Arg.Any<bool>())
            .Returns(new PagedResult<GenreAssignmentListing>(0, 1, 0, 10, None));
        var id = Guid.NewGuid();
        await FanSubGenreEndpoints.ListWorkAssignments(id, new DefaultHttpContext(), queries, Substitute.For<IAuthorizationService>(),
            search: "  " + new string('x', 210) + "  ", letter: " ");
        await queries.Received(1).ListWorkAssignments(id,
            Arg.Is<ListRequest>(request => request.Search == Some(new string('x', 200))
                && request.Letter.IsNone()), DeletionState.Active, Arg.Any<CancellationToken>(), true);
        await FanSubGenreEndpoints.ListWorkAssignments(id, new DefaultHttpContext(), queries, Substitute.For<IAuthorizationService>(), search: "  ");
        await queries.Received(1).ListWorkAssignments(id,
            Arg.Is<ListRequest>(request => request.Search.IsNone() && request.Letter.IsNone()),
            DeletionState.Active, Arg.Any<CancellationToken>(), true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeletedAssignmentsRequireDeveloperGrant(bool property)
    {
        var queries = Substitute.For<IFanSubGenreQueries>();
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant)
            .Returns(AuthorizationResult.Failed());
        var owner = Guid.NewGuid();
        var page = new PagedResult<GenreAssignmentListing>(0, 1, 0, 10, None);
        queries.ListIntellectualPropertyAssignments(owner, Arg.Any<ListRequest>(), DeletionState.Deleted,
            Arg.Any<CancellationToken>(), true).Returns(page);
        queries.ListWorkAssignments(owner, Arg.Any<ListRequest>(), DeletionState.Deleted,
            Arg.Any<CancellationToken>(), true).Returns(page);

        async Task<IResult> List() => property
            ? await FanSubGenreEndpoints.ListPropertyAssignments(owner, new DefaultHttpContext(), queries, authorization, deleted: true)
            : await FanSubGenreEndpoints.ListWorkAssignments(owner, new DefaultHttpContext(), queries, authorization, deleted: true);

        Assert.Equal(403, Assert.IsAssignableFrom<IStatusCodeHttpResult>(await List()).StatusCode);
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant)
            .Returns(AuthorizationResult.Success());
        Assert.IsType<JsonHttpResult<GenreAssignmentsResponse>>(await List());
        if (property)
        {
            await queries.Received(1).ListIntellectualPropertyAssignments(owner, Arg.Any<ListRequest>(),
                DeletionState.Deleted, Arg.Any<CancellationToken>(), true);
        }
        else
        {
            await queries.Received(1).ListWorkAssignments(owner, Arg.Any<ListRequest>(),
                DeletionState.Deleted, Arg.Any<CancellationToken>(), true);
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task CreateForwardsBothIdsAndCancellationAndMapsSaveResult(bool property, bool saved)
    {
        var ownerId = Guid.NewGuid();
        var genreId = Guid.NewGuid();
        var assignmentId = Guid.NewGuid();
        VersionedSaveResult saveResult = saved
            ? new VersionedSaveResult.Saved(new VersionedKey<Guid>(assignmentId, 4))
            : new VersionedSaveResult.VersionConflict();
        var propertyCommands = Substitute.For<IVersionedCommands<IntellectualPropertyGenreDraft>>();
        var workCommands = Substitute.For<IVersionedCommands<WorkGenreDraft>>();
        propertyCommands.Create(Arg.Any<IntellectualPropertyGenreDraft>(), Arg.Any<CancellationToken>())
            .Returns(saveResult);
        workCommands.Create(Arg.Any<WorkGenreDraft>(), Arg.Any<CancellationToken>()).Returns(saveResult);
        using var cancellation = new CancellationTokenSource();
        var http = new DefaultHttpContext { RequestAborted = cancellation.Token };

        var result = property
            ? await FanSubGenreEndpoints.CreatePropertyAssignment(ownerId, genreId, http, propertyCommands)
            : await FanSubGenreEndpoints.CreateWorkAssignment(ownerId, genreId, http, workCommands);

        if (saved)
        {
            var response = Assert.IsType<JsonHttpResult<VersionedSavedResponse>>(result).Value;
            Assert.Equal(new VersionedSavedResponse(assignmentId, 4),
                response);
            AssertSchema("versionedSavedResponse", response);
        }
        else
        {
            var response = Assert.IsType<Conflict<VersionedConflictResponse>>(result).Value;
            Assert.Equal(new VersionedConflictResponse(VersionedSaveResultExtensions.VersionConflictReason),
                response);
            AssertSchema("conflictResponse", response);
        }
        if (property)
        {
            await propertyCommands.Received(1).Create(
                new IntellectualPropertyGenreDraft(ownerId, genreId), cancellation.Token);
            await workCommands.DidNotReceive().Create(Arg.Any<WorkGenreDraft>(), Arg.Any<CancellationToken>());
        }
        else
        {
            await workCommands.Received(1).Create(new WorkGenreDraft(ownerId, genreId), cancellation.Token);
            await propertyCommands.DidNotReceive().Create(
                Arg.Any<IntellectualPropertyGenreDraft>(), Arg.Any<CancellationToken>());
        }
    }

    [Fact]
    public async Task DuplicateAssignmentReturnsTheRejectionReason()
    {
        var commands = Substitute.For<IVersionedCommands<WorkGenreDraft>>();
        commands.Create(Arg.Any<WorkGenreDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.Rejected(FanSubRejections.DuplicateAssignment));

        var result = await FanSubGenreEndpoints.CreateWorkAssignment(
            Guid.NewGuid(), Guid.NewGuid(), new DefaultHttpContext(), commands);

        var response = Assert.IsType<Conflict<VersionedConflictResponse>>(result).Value;
        Assert.Equal(FanSubRejections.DuplicateAssignment, response!.Reason);
        AssertSchema("conflictResponse", response);
    }

    [Fact]
    public async Task AssignmentRoutesRequireCatalogWriteAndModuleAvailability()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddFanSub();
        builder.Services.AddSingleton(Substitute.For<IModuleUsers>());
        builder.Services.AddSingleton(Substitute.For<IModuleIdentity>());
        builder.Services.AddSingleton(Substitute.For<IModuleFiles>());
        builder.Services.AddSingleton(Substitute.For<IContentLinks>());
        builder.Services.AddAuthorization();
        await using var application = builder.Build();
        application.UseFanSub();
        var endpoints = ((IEndpointRouteBuilder)application).DataSources
            .SelectMany(source => source.Endpoints).OfType<RouteEndpoint>().ToArray();

        AssertRoute("/fansub/manage/intellectual-properties/{intellectualPropertyId:guid}/genres", "GET");
        AssertRoute("/fansub/manage/works/{workId:guid}/genres", "GET");
        AssertRoute("/fansub/manage/works/{workId:guid}/genres/effective", "GET");
        AssertRoute("/fansub/manage/intellectual-properties/{intellectualPropertyId:guid}/genres/{genreId:guid}", "POST");
        AssertRoute("/fansub/manage/works/{workId:guid}/genres/{genreId:guid}", "POST");
        foreach (var scope in new[] { "intellectual-property-genres", "work-genres" })
        {
            AssertLifecycleRoute($"/fansub/manage/{scope}/{{id:guid}}/delete/observed", FanSubModuleNames.CatalogDeleteGrant);
            AssertLifecycleRoute($"/fansub/manage/{scope}/{{id:guid}}/restore/observed", ManagedListExtensions.DeletedRecordsGrant);
            AssertLifecycleRoute($"/fansub/manage/{scope}/{{id:guid}}/hard/delete/observed", ManagedListExtensions.DeletedRecordsGrant);
        }

        void AssertRoute(string path, string method)
        {
            var endpoint = Assert.Single(endpoints, item => item.RoutePattern.RawText == path
                && item.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) == true);
            Assert.Equal(FanSubModuleNames.CatalogWriteGrant, endpoint.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
            Assert.Equal(FanSubModule.Descriptor.Key, endpoint.Metadata.GetMetadata<ModuleEndpoint>()?.Key);
        }

        void AssertLifecycleRoute(string path, string grant)
        {
            var endpoint = Assert.Single(endpoints, item => item.RoutePattern.RawText == path
                && item.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("POST") == true);
            Assert.Equal(grant, endpoint.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
            Assert.Equal(FanSubModule.Descriptor.Key, endpoint.Metadata.GetMetadata<ModuleEndpoint>()?.Key);
        }
    }

    private static void AssertSchema<T>(string definition, T response)
    {
        var assembly = typeof(FunctionalExtensions).Assembly;
        var resource = Assert.Single(assembly.GetManifestResourceNames(),
            name => name.EndsWith(".fansub-genre-assignments-api-1.0.0.schema.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        var schema = JsonNode.Parse(stream)!;
        schema["$ref"] = $"#/$defs/{definition}";
        var json = JsonSerializer.SerializeToNode(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.True(JsonSchemaTestHelper.FromText(schema.ToJsonString())
            .Evaluate(JsonSerializer.SerializeToElement(json)).IsValid);
    }
}
