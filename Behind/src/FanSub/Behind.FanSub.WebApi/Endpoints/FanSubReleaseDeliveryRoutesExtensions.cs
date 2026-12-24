using Behind.Common.WebApi.Filters;
using Behind.Common.WebApi;
using Behind.FanSub.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.FanSub.WebApi.Endpoints;

public static class FanSubReleaseDeliveryRoutesExtensions
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapFanSubReleaseDeliveryEndpoints()
        {
            var routes = application.MapGroup("/fansub").WithTags("Translation deliveries");
            routes.MapGet("/manage/releases/{releaseId:guid}/deliveries", FanSubReleaseDeliveryEndpoints.ListDraft)
                .WithSummary("List delivery items for the current draft version.")
                .WithDescription("Append `?deleted=true` to list deleted items; that requires `RawDatabase.Manage`.")
                .Produces<ReleaseDeliveriesResponse>().Produces(400).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);
            routes.MapPost("/manage/releases/{releaseId:guid}/deliveries/links", FanSubReleaseDeliveryEndpoints.AddLink)
                .WithSummary("Add an HTTP(S) or magnet link to the current draft.")
                .Produces(201).Produces(400).Produces(401).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<CreateReleaseDeliveryLinkRequest>>();
            routes.MapPost("/teams/{teamId:guid}/releases/{releaseId:guid}/deliveries/files", FanSubReleaseDeliveryEndpoints.Upload)
                .WithSummary("Upload a file to the current draft as a raw request body.")
                .Produces(201).Produces(400).Produces(401).Produces(403).Produces(404).Produces(409).Produces(413)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);
            routes.MapPost("/manage/releases/{releaseId:guid}/deliveries/{itemId:guid}/delete", FanSubReleaseDeliveryEndpoints.Delete)
                .WithSummary("Remove an item from the current draft.")
                .Produces(204).Produces(400).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(FanSubModuleNames.TranslationDeleteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<DeleteReleaseDeliveryRequest>>();
            routes.MapPost(
                    "/manage/releases/{releaseId:guid}/deliveries/{itemId:guid}/delete/observed",
                    FanSubReleaseDeliveryEndpoints.DeleteObserved)
                .WithSummary("Remove an item using its observed lifecycle token.")
                .Produces(204).Produces(400).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(FanSubModuleNames.TranslationDeleteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<DeleteReleaseDeliveryObservedRequest>>();
            routes.MapPost(
                    "/manage/releases/{releaseId:guid}/deliveries/{itemId:guid}/restore/observed",
                    FanSubReleaseDeliveryEndpoints.RestoreObserved)
                .WithSummary("Restore a deleted item to the current draft using its observed lifecycle token.")
                .Produces(204).Produces(400).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<RestoreReleaseDeliveryObservedRequest>>();
            routes.MapPost("/manage/releases/{releaseId:guid}/deliveries/{itemId:guid}/hard/delete", FanSubReleaseDeliveryEndpoints.HardDelete)
                .WithSummary("Permanently remove an unsubmitted deleted item and its unreferenced file.")
                .Produces(204).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant);
            routes.MapPost(
                    "/manage/releases/{releaseId:guid}/deliveries/{itemId:guid}/hard/delete/observed",
                    FanSubReleaseDeliveryEndpoints.HardDeleteObserved)
                .WithSummary("Permanently remove a delivery item using its observed lifecycle token.")
                .Produces(204).Produces(400).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<HardDeleteReleaseDeliveryObservedRequest>>();
            routes.MapGet("/manage/releases/{releaseId:guid}/deliveries/{itemId:guid}/file", FanSubReleaseDeliveryEndpoints.DownloadDraft)
                .WithSummary("Download a file in the current draft.")
                .Produces(200, contentType: "application/octet-stream").Produces(403).Produces(404).Produces(413)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);
            routes.MapGet("/reader/releases/{releaseId:guid}/deliveries", FanSubReleaseDeliveryEndpoints.ListPublished)
                .WithSummary("List delivery items for the latest published release.")
                .Produces<ReleaseDeliveriesResponse>().Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.TranslationReadGrant);
            routes.MapGet("/reader/releases/{releaseId:guid}/deliveries/{itemId:guid}/file", FanSubReleaseDeliveryEndpoints.DownloadPublished)
                .WithSummary("Download a file from the latest published release.")
                .Produces(200, contentType: "application/octet-stream").Produces(403).Produces(404).Produces(413)
                .RequireAuthorization(FanSubModuleNames.TranslationReadGrant);
            routes.MapGet("/moderation/release-submissions/{submissionId:guid}/deliveries", FanSubReleaseDeliveryEndpoints.ListSubmission)
                .WithSummary("List delivery items in the exact submitted release version.")
                .Produces<ReleaseDeliveriesResponse>().Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.ReleaseSubmissionModerationGrant);
            routes.MapGet("/moderation/release-submissions/{submissionId:guid}/deliveries/{itemId:guid}/file", FanSubReleaseDeliveryEndpoints.DownloadSubmission)
                .WithSummary("Download a file from the exact submitted release version.")
                .Produces(200, contentType: "application/octet-stream").Produces(403).Produces(404).Produces(413)
                .RequireAuthorization(FanSubModuleNames.ReleaseSubmissionModerationGrant);
        }
    }
}
