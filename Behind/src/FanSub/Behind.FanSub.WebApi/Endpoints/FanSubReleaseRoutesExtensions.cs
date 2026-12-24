using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Filters;
using Behind.Common.WebApi.Middleware;
using Behind.FanSub.Common;
using Behind.FanSub.Database.DataTransferObjects;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.FanSub.WebApi.Endpoints;

public static class FanSubReleaseRoutesExtensions
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapFanSubReleaseEndpoints()
        {
            var releases = application.MapGroup("/fansub").WithTags("Translation");
            releases.MapGet("/manage/releases", FanSubReleaseEndpoints.Manage)
                .WithSummary("List releases for management.")
                .Produces<ReleasesResponse>()
                .Produces(403)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);
            releases.MapPost("/manage/releases", FanSubReleaseEndpoints.Create)
                .WithSummary("Create a translation release draft.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<CreateReleaseRequest>>();
            releases.MapPost("/manage/releases/{id:guid}", FanSubReleaseEndpoints.Update)
                .WithSummary("Save a new version of a translation release draft.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<UpdateReleaseRequest>>();
            releases.MapPost("/manage/releases/{id:guid}/publish", FanSubReleaseEndpoints.Publish)
                .WithSummary("Publish an approved release, or approve and publish a pending release as an eligible moderator.")
                .WithDescription(
                    "Publication verifies the submission and archive. An eligible moderator may approve a pending submission as part of publication.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<ReleaseArchiveLimitResponse>(413)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<PublishReleaseRequest>>();
            releases.MapPost("/manage/releases/{id:guid}/discard", FanSubReleaseEndpoints.Discard)
                .WithSummary("Discard the current draft without changing its published release.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant, FanSubModuleNames.TranslationDeleteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<DiscardReleaseDraftRequest>>();
            releases.MapGet("/manage/releases/{releaseId:guid}/credits", FanSubReleaseCreditEndpoints.List)
                .WithSummary("List credits for a draft release version.")
                .Produces<ReleaseCreditsResponse>().Produces(400).Produces(401).Produces(403)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);
            releases.MapGet(
                    "/manage/releases/{releaseId:guid}/checklist-items",
                    FanSubReleaseEditorEndpoints.ListChecklistItems)
                .WithSummary("List checklist items for an exact release version.")
                .Produces<ReleaseChecklistItemsResponse>().Produces(400).Produces(401).Produces(403)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);
            releases.MapPost(
                    "/manage/releases/{releaseId:guid}/checklist-items",
                    FanSubReleaseEditorEndpoints.CreateChecklistItem)
                .WithSummary("Add a checklist item to the current draft release version.")
                .Produces<VersionedSavedResponse>(201).Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<CreateReleaseChecklistItemRequest>>();
            releases.MapPost(
                    "/manage/releases/{releaseId:guid}/checklist-items/{id:guid}",
                    FanSubReleaseEditorEndpoints.UpdateChecklistItem)
                .WithSummary("Update a checklist item without changing its release version.")
                .Produces<VersionedSavedResponse>().Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<UpdateReleaseChecklistItemRequest>>();
            releases.MapPost(
                    "/manage/releases/{releaseId:guid}/checklist-items/{id:guid}/delete",
                    FanSubReleaseEditorEndpoints.DeleteChecklistItem)
                .WithSummary("Delete a checklist item using exact item and release versions.")
                .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<DeleteReleaseChecklistItemRequest>>();
            releases.MapGet(
                    "/manage/releases/{releaseId:guid}/teams",
                    FanSubReleaseEditorEndpoints.ListTeamMemberships)
                .WithSummary("List teams participating in an exact release version.")
                .Produces<ReleaseTeamMembershipsResponse>().Produces(400).Produces(401).Produces(403)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);
            releases.MapPost(
                    "/manage/releases/{releaseId:guid}/teams",
                    FanSubReleaseEditorEndpoints.AddTeamMembership)
                .WithSummary("Add a team to the current draft release version.")
                .Produces<VersionedSavedResponse>(201).Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<AddReleaseTeamMembershipRequest>>();
            releases.MapPost(
                    "/manage/releases/{releaseId:guid}/teams/{id:guid}/delete",
                    FanSubReleaseEditorEndpoints.DeleteTeamMembership)
                .WithSummary("Remove a team using exact membership and release versions.")
                .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<DeleteReleaseTeamMembershipRequest>>();
            releases.MapPost(
                    "/manage/releases/{releaseId:guid}/submit",
                    FanSubReleaseEditorEndpoints.Submit)
                .WithSummary("Submit the exact current release version as the signed-in account.")
                .Produces<VersionedSavedResponse>().Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<SubmitReleaseRequest>>();
            releases.MapPost(
                    "/manage/releases/{releaseId:guid}/complete",
                    FanSubReleaseEditorEndpoints.Complete)
                .WithSummary("Submit a draft or immediately publish it when the signed-in moderator belongs to a participating team.")
                .Produces<CompleteReleaseResponse>().Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces(413).Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<SubmitReleaseRequest>>();
            releases.MapGet(
                    "/translation/work-units",
                    FanSubReleaseEditorEndpoints.ListWorkUnitChoices)
                .WithSummary("Search active work units available to translation editors.")
                .Produces<TranslationWorkUnitsResponse>().Produces(400).Produces(401).Produces(403)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);
            releases.MapGet(
                    "/translation/teams",
                    FanSubReleaseEditorEndpoints.ListTeamChoices)
                .WithSummary("Search active team profiles available to translation editors.")
                .Produces<TranslationTeamsResponse>().Produces(400).Produces(401).Produces(403)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);
            releases.MapGet(
                    "/translation/accounts",
                    FanSubReleaseEditorEndpoints.SearchAccounts)
                .WithSummary("Search bounded public account labels for release credits.")
                .WithDescription(
                    "Returns only account IDs and public user labels; email, profile pictures and other private fields are not returned.")
                .Produces<TranslationAccountChoicesResponse>().Produces(400).Produces(401).Produces(403)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);
            releases.MapGet("/moderation/releases/{releaseId:guid}/credits", FanSubReleaseCreditEndpoints.List)
                .WithSummary("Review credits for a submitted release version.")
                .Produces<ReleaseCreditsResponse>().Produces(400).Produces(401).Produces(403)
                .RequireAuthorization(FanSubModuleNames.ReleaseSubmissionModerationGrant);
            releases.MapPost("/manage/releases/{releaseId:guid}/credits", FanSubReleaseCreditEndpoints.Create)
                .WithSummary("Add a credit, optionally linked to an account, to a draft release.")
                .Produces<VersionedSavedResponse>(201).Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<CreateReleaseCreditRequest>>();
            releases.MapPost("/manage/release-credits/{id:guid}/delete", async (
                    Guid id,
                    IVersionedCommands<ReleaseCreditDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.Delete(id, cancellationToken)).ToNoContentResult())
                .WithSummary("Remove a credit from a draft release.")
                .Produces(204).Produces(401).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);
            releases.MapGet("/manage/release-credits/{id:guid}/lifecycle", async (
                    Guid id,
                    IVersionedCommands<ReleaseCreditDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.ObserveLifecycle(id, cancellationToken)).ToResult())
                .WithSummary("Read the current version and lifecycle token for a release credit.")
                .Produces<VersionedLifecycleSnapshot>().Produces(401).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);
            releases.MapPost("/manage/release-credits/{id:guid}/delete/observed", async (
                    Guid id,
                    VersionedLifecycleRequest request,
                    IVersionedCommands<ReleaseCreditDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.DeleteObserved(
                        id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
                .WithSummary("Remove a credit using its observed lifecycle token.")
                .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
            releases.MapGet("/downloads/{fileId:guid}", FanSubReleaseEndpoints.DownloadArchive)
                .WithSummary("Download the archive for the currently published release version.")
                .Produces(200, contentType: "application/zip")
                .Produces(401).Produces(403).Produces(404)
                .Produces<ReleaseArchiveLimitResponse>(413)
                .RequireAuthorization(FanSubModuleNames.TranslationReadGrant);
            releases.MapGet("/reader/releases/{releaseId:guid}/archive", FanSubReleaseEndpoints.DownloadPublishedReleaseArchive)
                .WithSummary("Download the current published archive for a release.")
                .Produces(200, contentType: "application/zip")
                .Produces(401).Produces(403).Produces(404)
                .Produces<ReleaseArchiveLimitResponse>(413)
                .RequireAuthorization(FanSubModuleNames.TranslationReadGrant);
            releases.MapPost("/manage/releases/{id:guid}/delete", async (
                    Guid id,
                    IVersionedCommands<ReleaseDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.Delete(id, cancellationToken)).ToNoContentResult())
                .WithSummary("Soft-delete a translation release.")
                .Produces(204).Produces(401).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.TranslationDeleteGrant);
            releases.MapPost("/manage/releases/{id:guid}/restore", async (
                    Guid id,
                    IVersionedCommands<ReleaseDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.Restore(id, cancellationToken)).ToNoContentResult())
                .WithSummary("Restore a deleted translation release.")
                .Produces(204).Produces(401).Produces(403).Produces(404)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant);
            releases.MapPost("/manage/releases/{id:guid}/hard/delete", async (
                    Guid id,
                    IVersionedCommands<ReleaseDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.HardDelete(id, cancellationToken)).ToResult())
                .WithSummary("Permanently delete an unreferenced translation release.")
                .Produces(204).Produces(401).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant);
            releases.MapPost("/manage/releases/{id:guid}/delete/observed", async (
                    Guid id,
                    VersionedLifecycleRequest request,
                    IVersionedCommands<ReleaseDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.DeleteObserved(
                        id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
                .WithSummary("Soft-delete a translation release using its observed lifecycle token.")
                .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TranslationDeleteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
            releases.MapPost("/manage/releases/{id:guid}/restore/observed", async (
                    Guid id,
                    VersionedLifecycleRequest request,
                    IVersionedCommands<ReleaseDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.RestoreObserved(
                        id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
                .WithSummary("Restore a translation release using its observed lifecycle token.")
                .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
            releases.MapPost("/manage/releases/{id:guid}/hard/delete/observed", async (
                    Guid id,
                    VersionedLifecycleRequest request,
                    IVersionedCommands<ReleaseDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.HardDeleteObserved(
                        id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
                .WithSummary("Permanently delete a translation release using its observed lifecycle token.")
                .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
            releases.MapGet("/manage/releases/{id:guid}/lifecycle", async (
                    Guid id,
                    IVersionedCommands<ReleaseDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.ObserveLifecycle(id, cancellationToken)).ToResult())
                .WithSummary("Read the current version and lifecycle token for a release.")
                .Produces<VersionedLifecycleSnapshot>().Produces(401).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.TranslationWriteGrant);
        }
    }
}
