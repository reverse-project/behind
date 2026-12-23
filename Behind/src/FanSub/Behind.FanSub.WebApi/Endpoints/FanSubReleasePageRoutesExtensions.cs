using Behind.FanSub.Common;
using Behind.FanSub.WebApi.Configuration;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Filters;
using Behind.Common.WebApi.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.FanSub.WebApi.Endpoints;

public static class FanSubReleasePageRoutesExtensions
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapFanSubReleasePageEndpoints()
        {
            var pages = application.MapGroup("/fansub")
                .WithTags("Translation pages");

            pages.MapGet(
                    "/pages/draft-preview/{token}",
                    FanSubReleasePageEndpoints.PreviewDraftPageWithToken)
                .WithSummary("Serve a draft page using its short-lived preview URL.")
                .Produces(200, contentType: "application/octet-stream")
                .Produces<ReleasePageLimitResponse>(413)
                .Produces(404)
                .AllowAnonymous();

            pages.MapGet(
                    "/reader/releases/{releaseId:guid}",
                    FanSubReleasePageEndpoints.FindPublishedRelease)
                .WithSummary("Get the latest published translation release and its ordered pages.")
                .Produces<ReaderReleaseResponse>()
                .Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.TranslationReadGrant);

            pages.MapGet(
                    "/pages/images/{pageId:guid}",
                    FanSubReleasePageEndpoints.PreviewPublishedPage)
                .WithSummary("Serve a page image from the latest published release version.")
                .Produces(200)
                .Produces<ReleasePageLimitResponse>(413)
                .Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.TranslationReadGrant);

            pages.MapPost(
                    "/teams/{teamId:guid}/releases/{releaseId:guid}/pages",
                    FanSubReleasePageEndpoints.Upload)
                .WithSummary("Upload a team-scoped page image as a raw request body.")
                .WithDescription(
                    "Send the image bytes directly as the request body. Supply releaseVersion and fileName as query parameters.")
                .Produces<ReleasePageUploadResponse>(201)
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<ReleasePageLimitResponse>(413)
                .Produces(415)
                .Produces(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);

            pages.MapPost(
                    "/teams/{teamId:guid}/releases/{releaseId:guid}/pages/import",
                    FanSubReleasePageEndpoints.ImportZip)
                .WithSummary("Import ordered page images from a picture-only ZIP archive.")
                .WithDescription(
                    "Send a ZIP archive as the raw request body. Every file entry must be a supported image; directory entries are ignored. Imports are allowed only into an empty current draft.")
                .Produces<ReleasePagesResponse>(201)
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<ReleasePageImportLimitResponse>(413)
                .Produces(415)
                .Produces(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);

            pages.MapPost(
                    "/manage/releases/{releaseId:guid}/pages/reorder",
                    FanSubReleasePageEndpoints.ReorderLegacy)
                .WithSummary("Reorder all pages in a current translation draft.")
                .WithDescription(
                    "Legacy compatible route. The request includes the current release version and every page ID exactly once; concurrent page edits are not detected.")
                .Produces(204)
                .Produces(400).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<ReorderLegacyReleasePagesRequest>>();

            pages.MapPost(
                    "/manage/releases/{releaseId:guid}/pages/reorder/versioned",
                    FanSubReleasePageEndpoints.Reorder)
                .WithSummary("Reorder all pages using their observed versions.")
                .WithDescription(
                    "The request must include the current release version and every page ID with its observed page version exactly once. All versions are checked atomically.")
                .Produces(204)
                .Produces(400).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<ReorderReleasePagesRequest>>();

            pages.MapPost(
                    "/manage/releases/{releaseId:guid}/pages/{pageId:guid}/delete",
                    FanSubReleasePageEndpoints.DeleteDraftPageLegacy)
                .WithSummary("Soft-delete a page from the current translation draft.")
                .WithDescription(
                    "Legacy compatible route. The request checks the current release version but does not check the observed page version.")
                .Produces(204)
                .Produces(400).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(FanSubModuleNames.TranslationDeleteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<ReleasePageLegacyDeleteRequest>>();

            pages.MapPost(
                    "/manage/releases/{releaseId:guid}/pages/{pageId:guid}/delete/versioned",
                    FanSubReleasePageEndpoints.DeleteDraftPage)
                .WithSummary("Soft-delete a page using its observed page version.")
                .WithDescription("Both the current release version and observed page version are checked atomically.")
                .Produces(204)
                .Produces(400).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(FanSubModuleNames.TranslationDeleteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<ReleasePageDeleteRequest>>();

            pages.MapPost(
                    "/manage/releases/{releaseId:guid}/pages/{pageId:guid}/delete/observed",
                    FanSubReleasePageEndpoints.DeleteDraftPageObserved)
                .WithSummary("Soft-delete a page using its observed lifecycle token.")
                .WithDescription("The release version, page version, and lifecycle token are checked atomically.")
                .Produces(204)
                .Produces(400).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(FanSubModuleNames.TranslationDeleteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<ReleasePageObservedLifecycleRequest>>();

            pages.MapPost(
                    "/manage/releases/{releaseId:guid}/pages/{pageId:guid}/restore",
                    FanSubReleasePageEndpoints.RestoreDraftPage)
                .WithSummary("Restore a soft-deleted page to the current translation draft.")
                .Produces(204)
                .Produces(400).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<ReleasePageMutationRequest>>();

            pages.MapPost(
                    "/manage/releases/{releaseId:guid}/pages/{pageId:guid}/restore/observed",
                    FanSubReleasePageEndpoints.RestoreDraftPageObserved)
                .WithSummary("Restore a page using its observed lifecycle token.")
                .Produces(204)
                .Produces(400).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<ReleasePageObservedLifecycleRequest>>();

            pages.MapPost(
                    "/manage/releases/{releaseId:guid}/pages/{pageId:guid}/hard/delete",
                    FanSubReleasePageEndpoints.HardDeletePage)
                .WithSummary("Permanently delete a removed page and its unreferenced image.")
                .Produces(204)
                .Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant);

            pages.MapPost(
                    "/manage/releases/{releaseId:guid}/pages/{pageId:guid}/hard/delete/observed",
                    FanSubReleasePageEndpoints.HardDeletePageObserved)
                .WithSummary("Permanently delete a page using its observed lifecycle token.")
                .Produces(204)
                .Produces(400).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<ReleasePageObservedLifecycleRequest>>();

            pages.MapGet(
                    "/manage/releases/{releaseId:guid}/pages",
                    FanSubReleasePageEndpoints.ListDraft)
                .WithSummary("List pages in a current translation draft.")
                .WithDescription("Append `?deleted=true` to list deleted pages; that requires `RawDatabase.Manage`.")
                .Produces<ReleasePagesResponse>()
                .Produces(400).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);

            pages.MapGet(
                    "/manage/releases/{releaseId:guid}/pages/{pageId:guid}",
                    FanSubReleasePageEndpoints.PreviewDraftPage)
                .WithSummary("Preview a page from a current translation draft.")
                .Produces(200)
                .Produces<ReleasePageLimitResponse>(413)
                .Produces(400).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);

            pages.MapGet(
                    "/manage/releases/{releaseId:guid}/pages/{pageId:guid}/preview-url",
                    FanSubReleasePageEndpoints.CreateDraftPreviewUrl)
                .WithSummary("Issue a short-lived URL for a page in the current translation draft.")
                .Produces<ReleasePagePreviewUrlResponse>()
                .Produces(400).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);
        }
    }
}
