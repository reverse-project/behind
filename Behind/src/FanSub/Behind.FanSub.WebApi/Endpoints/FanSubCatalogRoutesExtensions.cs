using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Filters;
using Behind.FanSub.Common;
using Behind.FanSub.Database.DataTransferObjects;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.FanSub.WebApi.Endpoints;

public static class FanSubCatalogRoutesExtensions
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapFanSubCatalogEndpoints()
        {
            var catalog = application.MapGroup("/fansub").WithTags("Catalog");
            catalog.MapGet("/catalog/filter-choices", FanSubPublicTeamEndpoints.FilterChoices)
                .WithSummary("List visible participating team names and assigned genres for catalog selection controls.")
                .Produces<PublicCatalogFilterChoicesResponse>().Produces(403)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapGet("/catalog/teams", FanSubPublicTeamEndpoints.List)
                .WithSummary("List public translation team profiles and published-release statistics.")
                .WithDescription("Searches team names and short codes and optionally filters by an exact published language before counting and paging. Statistics respect content locale, age, deletion and public release visibility.")
                .Produces<PublicTeamsResponse>().ProducesValidationProblem().Produces(403)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapGet("/catalog/teams/{id:guid}", FanSubPublicTeamEndpoints.Find)
                .WithSummary("Get a public translation team profile and published-release statistics.")
                .Produces<PublicTeamProfileResponse>().Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapGet("/catalog/teams/{id:guid}/logos/{logoId:guid}", FanSubPublicTeamEndpoints.Logo)
                .WithSummary("Serve the current logo of an active public translation team.")
                .Produces(200).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapGet(
                    "/catalog/intellectual-properties",
                    FanSubPublicCatalogEndpoints.ListPublicIntellectualProperties)
                .WithSummary("List publicly visible intellectual properties.")
                .WithDescription("Combines IP name, participating published-release team name or ID, genre, work kind and status filters before counting and paging.")
                .Produces<PublicCatalogResponse>()
                .ProducesValidationProblem()
                .Produces(403)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapGet(
                    "/catalog/intellectual-properties/{id:guid}",
                    FanSubPublicCatalogEndpoints.FindPublicIntellectualProperty)
                .WithSummary("Get public details for an intellectual property.")
                .WithDescription("Includes only visible works, work units, relationships, aliases, genres, and published release links.")
                .Produces<PublicIntellectualPropertyResponse>()
                .Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapGet(
                    "/catalog/intellectual-properties/{id:guid}/releases",
                    FanSubPublicCatalogEndpoints.ListPublicReleases)
                .WithSummary("List visible published translations for an intellectual property.")
                .Produces<PublicCatalogReleasesResponse>()
                .Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.TranslationReadGrant);
            catalog.MapGet(
                    "/catalog/intellectual-properties/{id:guid}/header-images/{imageId:guid}",
                    FanSubPublicCatalogEndpoints.HeaderImage)
                .WithSummary("Serve the current public header image for an intellectual property.")
                .Produces(200)
                .Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapGet(
                    "/catalog/intellectual-properties/{id:guid}/cover-images/{imageId:guid}",
                    FanSubCatalogCoverEndpoints.PublicIntellectualPropertyCoverImage)
                .WithSummary("Serve the current public cover image for an intellectual property.")
                .Produces(200).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapGet(
                    "/catalog/intellectual-properties/{intellectualPropertyId:guid}/works/{id:guid}/cover-images/{imageId:guid}",
                    FanSubCatalogCoverEndpoints.PublicWorkCoverImage)
                .WithSummary("Serve a work cover only while its parent intellectual property is publicly visible.")
                .Produces(200).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapGet(
                    "/catalog/intellectual-properties/{intellectualPropertyId:guid}/works/{workId:guid}/groups/{id:guid}/cover-images/{imageId:guid}",
                    FanSubCatalogCoverEndpoints.PublicWorkGroupCoverImage)
                .WithSummary("Serve the current cover of a visible work group.")
                .Produces(200).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapGet(
                    "/catalog/intellectual-properties/{intellectualPropertyId:guid}/works/{workId:guid}/units/{id:guid}/cover-images/{imageId:guid}",
                    FanSubCatalogCoverEndpoints.PublicWorkUnitCoverImage)
                .WithSummary("Serve the current cover of a work unit under a visible intellectual property.")
                .Produces(200).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapGet("/widgets/header", FanSubPublicCatalogEndpoints.HeaderWidget)
                .WithSummary("Select a visible intellectual-property header image for the site widget.")
                .Produces<FanSubHeaderWidgetResponse>()
                .Produces(403)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapGet("/widgets/releases", FanSubReleaseWidgetEndpoints.Latest)
                .WithSummary("List the latest publicly visible published catalog releases for the site widget.")
                .Produces<FanSubReleaseWidgetResponse>()
                .Produces(401).Produces(403)
                .RequireAuthorization(FanSubModuleNames.TranslationReadGrant);
            catalog.MapGet("/catalog/intellectual-properties/{id:guid}/likers", FanSubFavouriteEndpoints.ListPropertyUsers)
                .WithSummary("List users who like a visible intellectual property.")
                .Produces<FanSubLikersResponse>().Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapGet("/favourites/{kind}/{targetId:guid}", FanSubFavouriteEndpoints.Get)
                .WithSummary("Read the current user's favourite state.")
                .Produces<FanSubFavouriteStateResponse>().Produces(401).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapPut("/favourites/{kind}/{targetId:guid}", FanSubFavouriteEndpoints.Add)
                .WithSummary("Add a visible catalog entry to the current user's favourites.")
                .Produces(204).Produces(401).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapDelete("/favourites/{kind}/{targetId:guid}", FanSubFavouriteEndpoints.Remove)
                .WithSummary("Remove a catalog entry from the current user's favourites.")
                .Produces(204).Produces(401).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapGet("/work-subscriptions/{workId:guid}", FanSubWorkSubscriptionEndpoints.Get)
                .WithSummary("Read the current user's work subscription.")
                .Produces<FanSubWorkSubscriptionResponse>().Produces(401).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapPut("/work-subscriptions/{workId:guid}", FanSubWorkSubscriptionEndpoints.Add)
                .WithSummary("Subscribe to publications for a visible work.")
                .Produces(204).Produces(401).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            catalog.MapDelete("/work-subscriptions/{workId:guid}", FanSubWorkSubscriptionEndpoints.Remove)
                .WithSummary("Unsubscribe from work publications.")
                .Produces(204).Produces(401).Produces(403).Produces(409)
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);

            catalog.MapGet("/manage/intellectual-properties", FanSubCatalogEndpoints.ManageIntellectualProperties)
                .WithSummary("List intellectual properties for management.")
                .Produces<IntellectualPropertiesResponse>()
                .Produces(403)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapPost("/manage/intellectual-properties", FanSubCatalogEndpoints.CreateIntellectualProperty)
                .WithSummary("Create an intellectual property.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<IntellectualPropertyRequest>>();
            catalog.MapPost(
                    "/manage/intellectual-properties/{id:guid}",
                    FanSubCatalogEndpoints.UpdateIntellectualProperty)
                .WithSummary("Save a new version of an intellectual property.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<UpdateIntellectualPropertyRequest>>();
            catalog.MapPost(
                    "/manage/intellectual-properties/{id:guid}/header-image",
                    FanSubPublicCatalogEndpoints.UploadHeaderImage)
                .WithSummary("Upload or replace an intellectual property's header image.")
                .WithDescription(
                    "Send the image bytes as the request body and supply expectedVersion and fileName as query parameters.")
                .Produces<IntellectualPropertyHeaderImageUploadResponse>(201)
                .Produces(400).Produces(403).Produces(404)
                .Produces<IntellectualPropertyHeaderImageLimitResponse>(413)
                .Produces(415)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapPost(
                    "/manage/intellectual-properties/{id:guid}/cover-image",
                    FanSubCatalogCoverEndpoints.UploadIntellectualPropertyCoverImage)
                .WithSummary("Upload or replace an intellectual property's cover image.")
                .WithDescription("Send image bytes as the request body and expectedVersion and fileName as query parameters.")
                .Produces<CatalogCoverImageUploadResponse>(201)
                .Produces(400).Produces(403).Produces(404)
                .Produces<CatalogCoverImageLimitResponse>(413)
                .Produces(415).Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapPost(
                    "/manage/intellectual-properties/{id:guid}/cover-image/remove",
                    FanSubCatalogCoverEndpoints.RemoveIntellectualPropertyCoverImage)
                .WithSummary("Remove the current intellectual-property cover.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(403).Produces(404).Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapGet(
                    "/manage/intellectual-properties/{id:guid}/cover-images/{imageId:guid}",
                    FanSubCatalogCoverEndpoints.ManagementIntellectualPropertyCoverImage)
                .WithSummary("Serve the current intellectual-property cover to catalog managers.")
                .Produces(200).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            MapLifecycle<IntellectualPropertyDraft>(catalog, "/manage/intellectual-properties");
            catalog.MapGet("/manage/catalog-aliases", FanSubCatalogEndpoints.ManageCatalogAliases)
                .WithSummary("List aliases for an intellectual property or work.")
                .WithDescription("Searches alias names before counting and paging.")
                .Produces<CatalogAliasesResponse>()
                .Produces(403)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapPost("/manage/catalog-aliases", FanSubCatalogEndpoints.CreateCatalogAlias)
                .WithSummary("Create a catalog alias.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<CatalogAliasRequest>>();
            catalog.MapPost(
                    "/manage/catalog-aliases/{id:guid}",
                    FanSubCatalogEndpoints.UpdateCatalogAlias)
                .WithSummary("Save a new version of a catalog alias.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<UpdateCatalogAliasRequest>>();
            MapLifecycle<CatalogAliasDraft>(catalog, "/manage/catalog-aliases");

            catalog.MapGet("/manage/works", FanSubCatalogEndpoints.ManageWorks)
                .WithSummary("List works for management.")
                .Produces<WorksResponse>()
                .Produces(403)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapPost(
                    "/manage/intellectual-properties/{intellectualPropertyId:guid}/works",
                    FanSubCatalogEndpoints.CreateWork)
                .WithSummary("Create a work under an intellectual property.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<WorkRequest>>();
            catalog.MapPost(
                    "/manage/intellectual-properties/{intellectualPropertyId:guid}/works/{id:guid}",
                    FanSubCatalogEndpoints.UpdateWork)
                .WithSummary("Save a new version of a work.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<UpdateWorkRequest>>();
            catalog.MapPost(
                    "/manage/intellectual-properties/{intellectualPropertyId:guid}/works/{id:guid}/cover-image",
                    FanSubCatalogCoverEndpoints.UploadWorkCoverImage)
                .WithSummary("Upload or replace a work cover image.")
                .WithDescription("Send image bytes as the request body and expectedVersion and fileName as query parameters.")
                .Produces<CatalogCoverImageUploadResponse>(201)
                .Produces(400).Produces(403).Produces(404)
                .Produces<CatalogCoverImageLimitResponse>(413)
                .Produces(415).Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapPost(
                    "/manage/intellectual-properties/{intellectualPropertyId:guid}/works/{id:guid}/cover-image/remove",
                    FanSubCatalogCoverEndpoints.RemoveWorkCoverImage)
                .WithSummary("Remove the current work cover.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(403).Produces(404).Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapGet(
                    "/manage/intellectual-properties/{intellectualPropertyId:guid}/works/{id:guid}/cover-images/{imageId:guid}",
                    FanSubCatalogCoverEndpoints.ManagementWorkCoverImage)
                .WithSummary("Serve the current work cover to catalog managers.")
                .Produces(200).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            MapLifecycle<WorkDraft>(catalog, "/manage/works");

            catalog.MapGet(
                    "/manage/works/{workId:guid}/team-assignments",
                    FanSubWorkTeamAssignmentEndpoints.List)
                .WithSummary("List teams assigned to a work.")
                .Produces<WorkTeamAssignmentsResponse>()
                .Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapGet(
                    "/manage/works/{workId:guid}/team-choices",
                    FanSubWorkTeamAssignmentEndpoints.TeamChoices)
                .WithSummary("Search active teams available for assignment to a work.")
                .Produces<WorkTeamChoicesResponse>()
                .Produces(400).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapPost(
                    "/manage/works/{workId:guid}/team-assignments",
                    FanSubWorkTeamAssignmentEndpoints.Assign)
                .WithSummary("Assign a team to a work.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<AssignWorkTeamRequest>>();
            catalog.MapPost(
                    "/manage/works/{workId:guid}/team-assignments/{assignmentId:guid}/remove",
                    FanSubWorkTeamAssignmentEndpoints.Remove)
                .WithSummary("Remove a team assignment from a work.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<RemoveWorkTeamAssignmentRequest>>();

            catalog.MapGet("/manage/works/{workId:guid}/groups", FanSubCatalogEndpoints.ManageWorkGroups)
                .WithSummary("List a work's manga volumes or anime-series seasons.")
                .Produces<WorkGroupsResponse>().Produces(401).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            MapLifecycle<WorkGroupDraft>(catalog, "/manage/work-groups");
            catalog.MapPost("/manage/works/{workId:guid}/groups", FanSubCatalogEndpoints.CreateWorkGroup)
                .WithSummary("Create a manga volume or anime-series season.")
                .Produces<VersionedSavedResponse>().Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<WorkGroupRequest>>();
            catalog.MapPost("/manage/works/{workId:guid}/groups/{id:guid}", FanSubCatalogEndpoints.UpdateWorkGroup)
                .WithSummary("Save a new version of a volume or season.")
                .Produces<VersionedSavedResponse>().Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<UpdateWorkGroupRequest>>();
            catalog.MapPost("/manage/works/{workId:guid}/groups/{id:guid}/cover-image",
                    FanSubCatalogCoverEndpoints.UploadWorkGroupCoverImage)
                .WithSummary("Upload or replace a work group cover.")
                .WithDescription("Send image bytes as the request body and expectedVersion and fileName as query parameters.")
                .Produces<CatalogCoverImageUploadResponse>(201).Produces(400).Produces(403).Produces(404)
                .Produces<CatalogCoverImageLimitResponse>(413).Produces(415).Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapPost("/manage/works/{workId:guid}/groups/{id:guid}/cover-image/remove",
                    FanSubCatalogCoverEndpoints.RemoveWorkGroupCoverImage)
                .WithSummary("Remove the current work group cover.")
                .Produces<VersionedSavedResponse>().Produces(400).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapGet("/manage/works/{workId:guid}/groups/{id:guid}/cover-images/{imageId:guid}",
                    FanSubCatalogCoverEndpoints.ManagementWorkGroupCoverImage)
                .WithSummary("Serve the current work group cover to catalog managers.")
                .Produces(200).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapPost("/manage/works/{workId:guid}/units/{id:guid}/cover-image",
                    FanSubCatalogCoverEndpoints.UploadWorkUnitCoverImage)
                .WithSummary("Upload or replace a work-unit cover.")
                .WithDescription("Send image bytes as the request body and expectedVersion and fileName as query parameters.")
                .Produces<CatalogCoverImageUploadResponse>(201).Produces(400).Produces(403).Produces(404)
                .Produces<CatalogCoverImageLimitResponse>(413).Produces(415).Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapPost("/manage/works/{workId:guid}/units/{id:guid}/cover-image/remove",
                    FanSubCatalogCoverEndpoints.RemoveWorkUnitCoverImage)
                .WithSummary("Remove the current work-unit cover.")
                .Produces<VersionedSavedResponse>().Produces(400).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapGet("/manage/works/{workId:guid}/units/{id:guid}/cover-images/{imageId:guid}",
                    FanSubCatalogCoverEndpoints.ManagementWorkUnitCoverImage)
                .WithSummary("Serve the current work-unit cover to catalog managers.")
                .Produces(200).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapPost("/manage/works/{workId:guid}/units/{id:guid}/group", FanSubCatalogEndpoints.SetWorkUnitGroup)
                .WithSummary("Assign a unit to a volume or season, or remove its assignment.")
                .Produces<VersionedSavedResponse>().Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<SetWorkUnitGroupRequest>>();

            catalog.MapGet("/manage/works/{workId:guid}/units", FanSubCatalogEndpoints.ManageWorkUnits)
                .WithSummary("List work units for management.")
                .Produces<WorkUnitsResponse>()
                .Produces(403)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapPost("/manage/works/{workId:guid}/units", FanSubCatalogEndpoints.CreateWorkUnit)
                .WithSummary("Create a work unit.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<WorkUnitRequest>>();
            catalog.MapPost(
                    "/manage/works/{workId:guid}/units/{id:guid}",
                    FanSubCatalogEndpoints.UpdateWorkUnit)
                .WithSummary("Save a new version of a work unit.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<UpdateWorkUnitRequest>>();
            MapLifecycle<WorkUnitDraft>(catalog, "/manage/work-units");

            catalog.MapGet(
                    "/manage/works/{workId:guid}/relationships",
                    FanSubCatalogEndpoints.ManageWorkRelationships)
                .WithSummary("List relationships for a work.")
                .Produces<WorkRelationshipsResponse>()
                .Produces(403)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            catalog.MapPost(
                    "/manage/works/{sourceWorkId:guid}/relationships/{targetWorkId:guid}",
                    FanSubCatalogEndpoints.CreateWorkRelationship)
                .WithSummary("Create a relationship between works.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<WorkRelationshipRequest>>();
            catalog.MapPost(
                    "/manage/works/{sourceWorkId:guid}/relationships/{targetWorkId:guid}/{id:guid}",
                    FanSubCatalogEndpoints.UpdateWorkRelationship)
                .WithSummary("Save a new version of a work relationship.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<UpdateWorkRelationshipRequest>>();
            MapLifecycle<WorkRelationshipDraft>(catalog, "/manage/work-relationships");
        }
    }

    private static void MapLifecycle<TDraft>(RouteGroupBuilder catalog, string path)
    {
        catalog.MapGet(path + "/{id:guid}/lifecycle", async (
                Guid id,
                IVersionedCommands<TDraft> commands,
                CancellationToken cancellationToken) =>
                (await commands.ObserveLifecycle(id, cancellationToken)).ToResult())
            .WithSummary("Read the current version and lifecycle token for a catalog record.")
            .Produces<VersionedLifecycleSnapshot>().Produces(401).Produces(403).Produces(404)
            .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
        catalog.MapPost(path + "/{id:guid}/delete", async (
                Guid id,
                IVersionedCommands<TDraft> commands,
                CancellationToken cancellationToken) =>
                (await commands.Delete(id, cancellationToken)).ToNoContentResult())
            .WithSummary("Soft-delete a catalog record.")
            .Produces(204).Produces(401).Produces(403).Produces(404)
            .RequireAuthorization(FanSubModuleNames.CatalogDeleteGrant);
        catalog.MapPost(path + "/{id:guid}/restore", async (
                Guid id,
                IVersionedCommands<TDraft> commands,
                CancellationToken cancellationToken) =>
                (await commands.Restore(id, cancellationToken)).ToNoContentResult())
            .WithSummary("Restore a deleted catalog record.")
            .Produces(204).Produces(401).Produces(403).Produces(404)
            .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant);
        catalog.MapPost(path + "/{id:guid}/hard/delete", async (
                Guid id,
                IVersionedCommands<TDraft> commands,
                CancellationToken cancellationToken) =>
                (await commands.HardDelete(id, cancellationToken)).ToResult())
            .WithSummary("Permanently delete an unreferenced catalog record.")
            .Produces(204).Produces(401).Produces(403).Produces(404).Produces(409)
            .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant);
        catalog.MapPost(path + "/{id:guid}/delete/observed", async (
                Guid id,
                VersionedLifecycleRequest request,
                IVersionedCommands<TDraft> commands,
                CancellationToken cancellationToken) =>
                (await commands.DeleteObserved(
                    id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
            .WithSummary("Soft-delete a catalog record using its observed lifecycle token.")
            .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
            .Produces<VersionedConflictResponse>(409)
            .RequireAuthorization(FanSubModuleNames.CatalogDeleteGrant)
            .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
        catalog.MapPost(path + "/{id:guid}/restore/observed", async (
                Guid id,
                VersionedLifecycleRequest request,
                IVersionedCommands<TDraft> commands,
                CancellationToken cancellationToken) =>
                (await commands.RestoreObserved(
                    id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
            .WithSummary("Restore a catalog record using its observed lifecycle token.")
            .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
            .Produces<VersionedConflictResponse>(409)
            .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
            .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
        catalog.MapPost(path + "/{id:guid}/hard/delete/observed", async (
                Guid id,
                VersionedLifecycleRequest request,
                IVersionedCommands<TDraft> commands,
                CancellationToken cancellationToken) =>
                (await commands.HardDeleteObserved(
                    id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
            .WithSummary("Permanently delete a catalog record using its observed lifecycle token.")
            .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
            .Produces<VersionedConflictResponse>(409)
            .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
            .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
    }
}
