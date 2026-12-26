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
using Behind.FanSub.Domain;
using Behind.FanSub.WebApi;
using Behind.FanSub.WebApi.Endpoints;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Claims;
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

public sealed class FanSubCatalogLinkEndpointsTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task CreateAndUpdateRequireOwnerAndKind(int missing)
    {
        var commands = Substitute.For<IFanSubCatalogLinkCommands>();
        CatalogLinkOwnerScope? scope = missing == 0 ? null : CatalogLinkOwnerScope.Work;
        Guid? owner = missing == 1 ? null : Guid.NewGuid();
        CatalogLinkKind? kind = missing == 2 ? null : CatalogLinkKind.Purchase;
        var http = new DefaultHttpContext();

        Assert.IsType<BadRequest>(await FanSubCatalogLinkEndpoints.Create(
            new CreateCatalogLinkRequest(scope, owner, kind, "Shop", "https://example.org"), http, commands));
        Assert.IsType<BadRequest>(await FanSubCatalogLinkEndpoints.Update(
            Guid.NewGuid(), new UpdateCatalogLinkRequest(scope, owner, kind, "Shop", "https://example.org", 1),
            http, commands));
        await commands.DidNotReceiveWithAnyArgs().Create(default, default, default!, default);
        await commands.DidNotReceiveWithAnyArgs().Update(default, default, default, default, default!, default);
    }

    [Theory]
    [InlineData(CatalogLinkLifecycleResult.Applied, 204)]
    [InlineData(CatalogLinkLifecycleResult.NotFound, 404)]
    [InlineData(CatalogLinkLifecycleResult.VersionConflict, 409)]
    [InlineData(CatalogLinkLifecycleResult.Rejected, 409)]
    public async Task RestoreAndHardDeleteMapLifecycleResults(CatalogLinkLifecycleResult state, int expectedStatus)
    {
        var commands = Substitute.For<IFanSubCatalogLinkCommands>();
        var id = Guid.NewGuid();
        var http = new DefaultHttpContext();
        commands.Restore(id, 4, http.RequestAborted).Returns(state);
        commands.HardDelete(id, 4, http.RequestAborted).Returns(state);
        commands.RestoreObserved(id, 4, 7, http.RequestAborted).Returns(state);
        commands.HardDeleteObserved(id, 4, 7, http.RequestAborted).Returns(state);

        Assert.Equal(expectedStatus, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubCatalogLinkEndpoints.Restore(id, new CatalogLinkLifecycleRequest(4), http, commands)).StatusCode);
        Assert.Equal(expectedStatus, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubCatalogLinkEndpoints.HardDelete(id, new CatalogLinkLifecycleRequest(4), http, commands)).StatusCode);
        Assert.Equal(expectedStatus, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubCatalogLinkEndpoints.RestoreObserved(id, new CatalogLinkObservedLifecycleRequest(4, 7), http, commands)).StatusCode);
        Assert.Equal(expectedStatus, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubCatalogLinkEndpoints.HardDeleteObserved(id, new CatalogLinkObservedLifecycleRequest(4, 7), http, commands)).StatusCode);
    }

    [Theory]
    [InlineData("ip", CatalogLinkOwnerScope.IntellectualProperty)]
    [InlineData("work", CatalogLinkOwnerScope.Work)]
    [InlineData("unit", CatalogLinkOwnerScope.WorkUnit)]
    [InlineData("group", CatalogLinkOwnerScope.WorkGroup)]
    public async Task PublicListRequiresVisibleOwnerAndMapsScope(string kind, CatalogLinkOwnerScope scope)
    {
        var id = Guid.NewGuid();
        var visibility = Substitute.For<IFanSubFavourites>();
        var queries = Substitute.For<IFanSubCatalogLinkQueries>();
        var http = new DefaultHttpContext();
        Assert.IsType<NotFound>(await FanSubCatalogLinkEndpoints.ListPublic(kind, id, http, visibility, queries));
        await queries.DidNotReceive().List(
            Arg.Any<CatalogLinkOwnerScope>(), Arg.Any<Guid>(), Arg.Any<ListRequest>(),
            Arg.Any<DeletionState>(), Arg.Any<CancellationToken>());
        if (scope == CatalogLinkOwnerScope.WorkGroup)
        {
            queries.IsVisibleOwner(scope, id, Arg.Any<CancellationToken>()).Returns(true);
        }
        else
        {
            visibility.IsVisible(kind, id, Arg.Any<CancellationToken>()).Returns(true);
        }
        var link = new CatalogLinkListing(
            Guid.NewGuid(), 2, scope, id, CatalogLinkKind.Purchase, "Shop", "https://example.org", false);
        queries.List(scope, id, Arg.Any<ListRequest>(), DeletionState.Active, Arg.Any<CancellationToken>())
            .Returns(new PagedResult<CatalogLinkListing>(1, 1, 1, 20, Some<IEnumerable<CatalogLinkListing>>([link])));

        var response = Assert.IsType<JsonHttpResult<CatalogLinksResponse>>(
            await FanSubCatalogLinkEndpoints.ListPublic(kind, id, http, visibility, queries));
        Assert.Equal(link.Id, Assert.Single(response.Value!.Items.Items).Id);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
        Assert.IsType<NotFound>(await FanSubCatalogLinkEndpoints.ListPublic("other", id, http, visibility, queries));
    }

    [Fact]
    public async Task ManagedListForwardsFiltersAndProtectsDeletedRecords()
    {
        var owner = Guid.NewGuid();
        var queries = Substitute.For<IFanSubCatalogLinkQueries>();
        var authorization = Substitute.For<IAuthorizationService>();
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant)
            .Returns(AuthorizationResult.Failed());
        var http = new DefaultHttpContext();
        queries.List(CatalogLinkOwnerScope.Work, owner, Arg.Any<ListRequest>(), Arg.Any<DeletionState>(),
                Arg.Any<CancellationToken>(), Arg.Any<CatalogLinkKind?>())
            .Returns(new PagedResult<CatalogLinkListing>(0, 2, 0, 1, None));
        var response = await FanSubCatalogLinkEndpoints.ManageList(http, queries, authorization,
            CatalogLinkOwnerScope.Work, owner, 2, 1, false, "  SHOP  ", CatalogLinkKind.Purchase);
        Assert.IsType<JsonHttpResult<CatalogLinksResponse>>(response);
        await queries.Received(1).List(CatalogLinkOwnerScope.Work, owner,
            Arg.Is<ListRequest>(request => request.Search == Some("SHOP") && request.Flipper.Index == 2 && request.Flipper.Size == 1),
            DeletionState.Active, Arg.Any<CancellationToken>(), CatalogLinkKind.Purchase);
        Assert.Equal("no-store", http.Response.Headers.CacheControl);
        Assert.Equal(403, Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await FanSubCatalogLinkEndpoints.ManageList(http, queries, authorization,
                CatalogLinkOwnerScope.Work, owner, deleted: true, search: "shop", kind: CatalogLinkKind.Purchase)).StatusCode);
        authorization.AuthorizeAsync(Arg.Any<ClaimsPrincipal>(), Arg.Any<object?>(), ManagedListExtensions.DeletedRecordsGrant)
            .Returns(AuthorizationResult.Success());
        await FanSubCatalogLinkEndpoints.ManageList(http, queries, authorization,
            CatalogLinkOwnerScope.Work, owner, deleted: true, search: "shop", kind: CatalogLinkKind.Purchase);
        await queries.Received(1).List(CatalogLinkOwnerScope.Work, owner, Arg.Any<ListRequest>(),
            DeletionState.Deleted, Arg.Any<CancellationToken>(), CatalogLinkKind.Purchase);
        Assert.IsType<BadRequest>(await FanSubCatalogLinkEndpoints.ManageList(http, queries, authorization,
            CatalogLinkOwnerScope.Work, owner, kind: (CatalogLinkKind)99));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ManagedListRejectsInvalidOwnerFilters(int invalid)
    {
        var queries = Substitute.For<IFanSubCatalogLinkQueries>();
        CatalogLinkOwnerScope? scope = invalid switch
        {
            0 => null,
            1 => (CatalogLinkOwnerScope)999,
            _ => CatalogLinkOwnerScope.Work
        };
        Guid? owner = invalid switch
        {
            2 => null,
            3 => Guid.Empty,
            _ => Guid.NewGuid()
        };

        Assert.IsType<BadRequest>(await FanSubCatalogLinkEndpoints.ManageList(
            new DefaultHttpContext(), queries, Substitute.For<IAuthorizationService>(), scope, owner));
        await queries.DidNotReceiveWithAnyArgs().List(default, default, default!, default, default, default);
    }

    [Fact]
    public async Task MutationsForwardObservedVersionAndReturnConflicts()
    {
        var commands = Substitute.For<IFanSubCatalogLinkCommands>();
        var id = Guid.NewGuid();
        var owner = Guid.NewGuid();
        commands.Update(id, 4, CatalogLinkOwnerScope.WorkUnit, owner,
                Arg.Any<CatalogLinkDraft>(), Arg.Any<CancellationToken>())
            .Returns(new VersionedSaveResult.VersionConflict());
        var request = new UpdateCatalogLinkRequest(
            CatalogLinkOwnerScope.WorkUnit, owner, CatalogLinkKind.Purchase, "Shop", "https://example.org", 4);
        Assert.IsType<Conflict<VersionedConflictResponse>>(
            await FanSubCatalogLinkEndpoints.Update(id, request, new DefaultHttpContext(), commands));
        await commands.Received(1).Update(id, 4, CatalogLinkOwnerScope.WorkUnit, owner,
            new CatalogLinkDraft(CatalogLinkKind.Purchase, "Shop", "https://example.org"), Arg.Any<CancellationToken>());
        commands.Delete(id, 4, Arg.Any<CancellationToken>()).Returns(CatalogLinkLifecycleResult.VersionConflict);
        Assert.IsType<Conflict<VersionedConflictResponse>>(await FanSubCatalogLinkEndpoints.Delete(
            id, new CatalogLinkLifecycleRequest(4), new DefaultHttpContext(), commands));
        commands.DeleteObserved(id, 4, 7, Arg.Any<CancellationToken>())
            .Returns(CatalogLinkLifecycleResult.VersionConflict);
        Assert.IsType<Conflict<VersionedConflictResponse>>(await FanSubCatalogLinkEndpoints.DeleteObserved(
            id, new CatalogLinkObservedLifecycleRequest(4, 7), new DefaultHttpContext(), commands));
        await commands.Received(1).DeleteObserved(id, 4, 7, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void SchemaAcceptsVolumePurchaseLinks()
    {
        var id = Guid.NewGuid();
        var request = new CreateCatalogLinkRequest(
            CatalogLinkOwnerScope.WorkGroup, id, CatalogLinkKind.Purchase, "Buy volume", "https://example.org");
        var response = new CatalogLinksResponse(new PageResponse<CatalogLinkResponse>(1, 1, 1, 20,
            [new CatalogLinkResponse(id, 1, CatalogLinkOwnerScope.WorkGroup, id,
                CatalogLinkKind.Purchase, "Buy volume", "https://example.org", false)]));
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.True(Schema("createCatalogLinkRequest").Evaluate(JsonSerializer.SerializeToNode(request, options)).IsValid);
        Assert.True(Schema("catalogLinksResponse").Evaluate(JsonSerializer.SerializeToNode(response, options)).IsValid);
    }

    [Fact]
    public void SchemaDescribesSerializedPageAndRequests()
    {
        var id = Guid.NewGuid();
        var page = new CatalogLinksResponse(new PageResponse<CatalogLinkResponse>(1, 1, 1, 20,
            [new CatalogLinkResponse(id, 1, CatalogLinkOwnerScope.Work, id,
                CatalogLinkKind.Purchase, "Shop", "https://example.org", false)]));
        var request = new CreateCatalogLinkRequest(
            CatalogLinkOwnerScope.Work, id, CatalogLinkKind.Purchase, "Shop", "https://example.org");
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        Assert.True(Schema("catalogLinksResponse").Evaluate(JsonSerializer.SerializeToNode(page, options)).IsValid);
        Assert.True(Schema("createCatalogLinkRequest").Evaluate(JsonSerializer.SerializeToNode(request, options)).IsValid);
        Assert.False(Schema("lifecycleRequest").Evaluate(JsonNode.Parse("""{"expectedVersion":0}""")).IsValid);
        Assert.True(Schema("observedLifecycleRequest").Evaluate(
            JsonNode.Parse("""{"expectedVersion":1,"expectedLifecycleToken":0}""")).IsValid);
        Assert.False(Schema("observedLifecycleRequest").Evaluate(
            JsonNode.Parse("""{"expectedVersion":1,"expectedLifecycleToken":-1}""")).IsValid);
    }

    [Fact]
    public async Task RoutesAreModuleScopedAndRequireTheirFeatureGrants()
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
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText?.Contains("catalog-links", StringComparison.Ordinal) == true
                               || endpoint.RoutePattern.RawText == "/fansub/catalog/{kind}/{ownerId:guid}/links")
            .ToArray();
        Assert.Equal(10, endpoints.Length);
        Assert.All(endpoints, endpoint => Assert.Equal(
            FanSubModule.Descriptor.Key, endpoint.Metadata.GetMetadata<ModuleEndpoint>()?.Key));
        AssertGrant("/fansub/catalog/{kind}/{ownerId:guid}/links", "GET", FanSubModuleNames.CatalogReadGrant);
        AssertGrant("/fansub/manage/catalog-links", "GET", FanSubModuleNames.CatalogWriteGrant);
        AssertGrant("/fansub/manage/catalog-links", "POST", FanSubModuleNames.CatalogWriteGrant);
        AssertGrant("/fansub/manage/catalog-links/{id:guid}", "POST", FanSubModuleNames.CatalogWriteGrant);
        AssertGrant("/fansub/manage/catalog-links/{id:guid}/delete/versioned", "POST", FanSubModuleNames.CatalogDeleteGrant);
        AssertGrant("/fansub/manage/catalog-links/{id:guid}/restore/versioned", "POST", ManagedListExtensions.DeletedRecordsGrant);
        AssertGrant("/fansub/manage/catalog-links/{id:guid}/hard/delete/versioned", "POST", ManagedListExtensions.DeletedRecordsGrant);
        AssertGrant("/fansub/manage/catalog-links/{id:guid}/delete/observed", "POST", FanSubModuleNames.CatalogDeleteGrant);
        AssertGrant("/fansub/manage/catalog-links/{id:guid}/restore/observed", "POST", ManagedListExtensions.DeletedRecordsGrant);
        AssertGrant("/fansub/manage/catalog-links/{id:guid}/hard/delete/observed", "POST", ManagedListExtensions.DeletedRecordsGrant);

        void AssertGrant(string route, string method, string grant)
        {
            var endpoint = Assert.Single(endpoints, item => item.RoutePattern.RawText == route
                && item.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) == true);
            Assert.Equal(grant, endpoint.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        }
    }

    private static JsonSchema Schema(string definition)
    {
        var assembly = typeof(FunctionalExtensions).Assembly;
        var resource = Assert.Single(assembly.GetManifestResourceNames(),
            name => name.EndsWith(".fansub-catalog-links-api-1.0.0.schema.json", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(resource)!;
        var schema = JsonNode.Parse(stream)!;
        schema["$ref"] = $"#/$defs/{definition}";
        return JsonSchemaTestHelper.FromText(schema.ToJsonString());
    }
}
