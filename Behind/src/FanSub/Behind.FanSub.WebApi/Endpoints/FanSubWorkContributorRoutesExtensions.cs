using Behind.FanSub.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.FanSub.WebApi.Endpoints;

public static class FanSubWorkContributorRoutesExtensions
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapFanSubWorkContributorEndpoints()
        {
            application.MapGet("/fansub/catalog/intellectual-properties/{propertyId:guid}/works/{workId:guid}/contributors",
                    FanSubWorkContributorEndpoints.List)
                .WithTags("Catalog")
                .WithSummary("List contributors to a work's visible published releases.")
                .Produces<PublicWorkContributorsResponse>().Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
        }
    }
}
