using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Filters;
using Behind.FanSub.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.FanSub.WebApi.Endpoints;

public static class FanSubCatalogLinkRoutesExtensions
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapFanSubCatalogLinkEndpoints()
        {
            var links = application.MapGroup("/fansub").WithTags("Catalog links");
            links.MapGet("/catalog/intellectual-properties/{propertyId:guid}/works/{workId:guid}/news-groups", FanSubWorkNewsEndpoints.ListPublic)
                .WithSummary("List visible news groups linked to a public work.")
                .Produces<IReadOnlyList<Behind.Common.WebApi.ContentLinks.ContentLinkTargetInfo>>().Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            links.MapGet("/manage/intellectual-properties/{propertyId:guid}/works/{workId:guid}/news-groups", FanSubWorkNewsEndpoints.ListManaged)
                .WithSummary("List visible news groups linked to a managed work.")
                .Produces<IReadOnlyList<Behind.Common.WebApi.ContentLinks.ContentLinkTargetInfo>>().Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            links.MapPut("/manage/intellectual-properties/{propertyId:guid}/works/{workId:guid}/news-groups/{categoryId:guid}", FanSubWorkNewsEndpoints.Add)
                .WithSummary("Link an active news group to a managed work.")
                .Produces(204).Produces(401).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            links.MapDelete("/manage/intellectual-properties/{propertyId:guid}/works/{workId:guid}/news-groups/{categoryId:guid}", FanSubWorkNewsEndpoints.Remove)
                .WithSummary("Unlink a news group from a managed work.")
                .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            links.MapGet("/catalog/{kind}/{ownerId:guid}/links", FanSubCatalogLinkEndpoints.ListPublic)
                .WithSummary("List links for a publicly visible catalog entry.")
                .Produces<CatalogLinksResponse>().Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            links.MapGet("/manage/catalog-links", FanSubCatalogLinkEndpoints.ManageList)
                .WithSummary("List links for a catalog entry.")
                .Produces<CatalogLinksResponse>().Produces(400).Produces(403)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            links.MapPost("/manage/catalog-links", FanSubCatalogLinkEndpoints.Create)
                .WithSummary("Create an informational catalog link.")
                .Produces<VersionedSavedResponse>().Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<CreateCatalogLinkRequest>>();
            links.MapPost("/manage/catalog-links/{id:guid}", FanSubCatalogLinkEndpoints.Update)
                .WithSummary("Save a new version of a catalog link.")
                .Produces<VersionedSavedResponse>().Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<UpdateCatalogLinkRequest>>();
            links.MapPost("/manage/catalog-links/{id:guid}/delete/versioned", FanSubCatalogLinkEndpoints.Delete)
                .WithSummary("Soft-delete the observed catalog-link version.")
                .Produces(StatusCodes.Status204NoContent).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogDeleteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<CatalogLinkLifecycleRequest>>();
            links.MapPost("/manage/catalog-links/{id:guid}/restore/versioned", FanSubCatalogLinkEndpoints.Restore)
                .WithSummary("Restore the observed deleted catalog-link version.")
                .Produces(StatusCodes.Status204NoContent).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<CatalogLinkLifecycleRequest>>();
            links.MapPost("/manage/catalog-links/{id:guid}/hard/delete/versioned", FanSubCatalogLinkEndpoints.HardDelete)
                .WithSummary("Permanently delete the observed deleted catalog-link version.")
                .Produces(StatusCodes.Status204NoContent).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<CatalogLinkLifecycleRequest>>();
            links.MapPost("/manage/catalog-links/{id:guid}/delete/observed", FanSubCatalogLinkEndpoints.DeleteObserved)
                .WithSummary("Soft-delete a catalog link using its observed lifecycle token.")
                .Produces(StatusCodes.Status204NoContent).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogDeleteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<CatalogLinkObservedLifecycleRequest>>();
            links.MapPost("/manage/catalog-links/{id:guid}/restore/observed", FanSubCatalogLinkEndpoints.RestoreObserved)
                .WithSummary("Restore a catalog link using its observed lifecycle token.")
                .Produces(StatusCodes.Status204NoContent).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<CatalogLinkObservedLifecycleRequest>>();
            links.MapPost("/manage/catalog-links/{id:guid}/hard/delete/observed", FanSubCatalogLinkEndpoints.HardDeleteObserved)
                .WithSummary("Permanently delete a catalog link using its observed lifecycle token.")
                .Produces(StatusCodes.Status204NoContent).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<CatalogLinkObservedLifecycleRequest>>();
        }
    }
}
