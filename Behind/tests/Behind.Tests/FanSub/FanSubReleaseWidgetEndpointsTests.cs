using System.Text.Json;
using Behind.Common;
using Behind.Common.Configuration;
using Behind.Common.Database.Modules;
using Behind.Common.WebApi;
using Behind.Common.WebApi.ContentLinks;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Database.DataTransferObjects;
using Behind.FanSub.Database.Queries;
using Behind.FanSub.Common;
using Behind.FanSub.WebApi;
using Behind.FanSub.WebApi.Endpoints;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.FanSub;

public sealed class FanSubReleaseWidgetEndpointsTests
{
    [Fact]
    public async Task LatestReturnsReaderLinksAndAuditedCreationTimes()
    {
        var id = Guid.NewGuid();
        var createdAt = new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
        var ordering = Substitute.For<IModuleCreationOrder>();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.ListLatestPublicReleases(ordering, 4, Arg.Any<CancellationToken>())
            .Returns([
                new LatestPublicReleaseListing(id, "Property", "Work", "Chapter 1", "hu-HU", Some(createdAt))
            ]);
        var context = new DefaultHttpContext();

        var result = Assert.IsType<JsonHttpResult<FanSubReleaseWidgetResponse>>(
            await FanSubReleaseWidgetEndpoints.Latest(context, queries, ordering, 4));
        var item = Assert.Single(result.Value!.Items);

        Assert.Equal("no-store", context.Response.Headers.CacheControl);
        Assert.Equal(id, item.Id);
        Assert.Equal("Property", item.IntellectualPropertyName);
        Assert.Equal("Work", item.WorkName);
        Assert.Equal("Chapter 1", item.WorkUnitName);
        Assert.Equal("hu-HU", item.Locale);
        Assert.Equal(createdAt, item.CreatedAt);
        Assert.Equal($"#/fansub/reader/{id}", item.Href);
        Assert.True(JsonSchemas.IsValid(
            "fansub-release-widget-api-1.0.0",
            JsonSerializer.SerializeToNode(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
    }

    [Fact]
    public async Task LatestBoundsTheRequestedResultCount()
    {
        var ordering = Substitute.For<IModuleCreationOrder>();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.ListLatestPublicReleases(ordering, 100, Arg.Any<CancellationToken>())
            .Returns(Array.Empty<LatestPublicReleaseListing>());

        var result = await FanSubReleaseWidgetEndpoints.Latest(
            new DefaultHttpContext(),
            queries,
            ordering,
            int.MaxValue);

        Assert.IsType<JsonHttpResult<FanSubReleaseWidgetResponse>>(result);
        await queries.Received(1).ListLatestPublicReleases(ordering, 100, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MissingCreationAuditTimeIsReturnedAsNull()
    {
        var id = Guid.NewGuid();
        var ordering = Substitute.For<IModuleCreationOrder>();
        var queries = Substitute.For<IFanSubCatalogQueries>();
        queries.ListLatestPublicReleases(ordering, 10, Arg.Any<CancellationToken>())
            .Returns([
                new LatestPublicReleaseListing(id, "Property", "Work", "Chapter", "en-US", None)
            ]);

        var result = Assert.IsType<JsonHttpResult<FanSubReleaseWidgetResponse>>(
            await FanSubReleaseWidgetEndpoints.Latest(new DefaultHttpContext(), queries, ordering));

        Assert.Null(Assert.Single(result.Value!.Items).CreatedAt);
        Assert.True(JsonSchemas.IsValid(
            "fansub-release-widget-api-1.0.0",
            JsonSerializer.SerializeToNode(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))));
    }

    [Fact]
    public async Task LatestRouteRequiresTheTranslationReadGrantAndModuleAvailability()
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
        var endpoint = Assert.Single(((IEndpointRouteBuilder)application).DataSources
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>(),
            route => route.RoutePattern.RawText == "/fansub/widgets/releases"
                     && route.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains("GET") == true);

        Assert.Equal(
            FanSubModuleNames.TranslationReadGrant,
            endpoint.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        Assert.Equal(
            FanSubModule.Descriptor.Key,
            endpoint.Metadata.GetMetadata<ModuleEndpoint>()?.Key);
    }
}
