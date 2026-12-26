using Behind.Common.WebApi.Middleware;
using Behind.Common.WebApi;
using Behind.Common.WebApi.ContentLinks;
using Behind.FanSub.Common;
using Behind.FanSub.WebApi;
using Behind.Common.Database.Modules;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;

namespace Behind.Tests.FanSub;

public sealed class FanSubWikiRoutesTests
{
    [Fact]
    public async Task WikiRoutesRequireTheExpectedGrantsAndFanSubAvailability()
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
            .Where(endpoint => endpoint.RoutePattern.RawText?.Contains("/wiki/", StringComparison.Ordinal) == true)
            .ToArray();

        Assert.Equal(17, endpoints.Length);
        foreach (var endpoint in endpoints)
        {
            Assert.Equal(
                FanSubModule.Descriptor.Key,
                endpoint.Metadata.GetMetadata<ModuleEndpoint>()?.Key);
        }

        AssertGrant("/fansub/wiki/pages", "GET", FanSubModuleNames.WikiReadGrant);
        AssertGrant("/fansub/wiki/pages/{id:guid}", "GET", FanSubModuleNames.WikiReadGrant);
        AssertGrant("/fansub/manage/wiki/pages", "GET", FanSubModuleNames.WikiWriteGrant);
        AssertGrant("/fansub/manage/wiki/pages/{id:guid}", "GET", FanSubModuleNames.WikiWriteGrant);
        AssertGrant("/fansub/manage/wiki/catalog/properties", "GET", FanSubModuleNames.WikiWriteGrant);
        AssertGrant("/fansub/manage/wiki/catalog/properties/{id:guid}", "GET", FanSubModuleNames.WikiWriteGrant);
        AssertGrant("/fansub/manage/wiki/catalog/works", "GET", FanSubModuleNames.WikiWriteGrant);
        AssertGrant("/fansub/manage/wiki/catalog/works/{id:guid}", "GET", FanSubModuleNames.WikiWriteGrant);
        AssertGrant("/fansub/manage/wiki/pages", "POST", FanSubModuleNames.WikiWriteGrant);
        AssertGrant("/fansub/manage/wiki/pages/{id:guid}", "POST", FanSubModuleNames.WikiWriteGrant);
        AssertGrant("/fansub/manage/wiki/pages/{id:guid}/publish", "POST", FanSubModuleNames.WikiWriteGrant);
        AssertGrant(
            "/fansub/manage/wiki/pages/{id:guid}/delete/versioned",
            "POST",
            FanSubModuleNames.WikiDeleteGrant);
        AssertGrant(
            "/fansub/manage/wiki/pages/{id:guid}/restore/versioned",
            "POST",
            ManagedListExtensions.DeletedRecordsGrant);
        AssertGrant(
            "/fansub/manage/wiki/pages/{id:guid}/hard/delete/versioned",
            "POST",
            ManagedListExtensions.DeletedRecordsGrant);
        AssertGrant(
            "/fansub/manage/wiki/pages/{id:guid}/delete/observed",
            "POST",
            FanSubModuleNames.WikiDeleteGrant);
        AssertGrant(
            "/fansub/manage/wiki/pages/{id:guid}/restore/observed",
            "POST",
            ManagedListExtensions.DeletedRecordsGrant);
        AssertGrant(
            "/fansub/manage/wiki/pages/{id:guid}/hard/delete/observed",
            "POST",
            ManagedListExtensions.DeletedRecordsGrant);

        void AssertGrant(string route, string method, string grant)
        {
            var endpoint = Assert.Single(endpoints, item =>
                item.RoutePattern.RawText == route
                && item.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods.Contains(method) == true);
            Assert.Equal(grant, endpoint.Metadata.GetMetadata<IAuthorizeData>()?.Policy);
        }
    }
}
