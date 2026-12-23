using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Filters;
using Behind.FanSub.Common;
using Behind.FanSub.Database.DataTransferObjects;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.FanSub.WebApi.Endpoints;

public static class FanSubTeamRoutesExtensions
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapFanSubTeamEndpoints()
        {
            var teams = application.MapGroup("/fansub").WithTags("Teams");
            teams.MapGet("/manage/teams", FanSubTeamEndpoints.Manage)
                .WithSummary("List teams for management.")
                .Produces<FanSubTeamsResponse>()
                .Produces(403)
                .RequireAuthorization(FanSubModuleNames.TeamWriteGrant);
            teams.MapPost("/manage/teams", FanSubTeamEndpoints.Create)
                .WithSummary("Create a team profile.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TeamWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<FanSubTeamRequest>>();
            teams.MapPost("/manage/teams/{id:guid}", FanSubTeamEndpoints.Update)
                .WithSummary("Save a new version of a team profile.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TeamWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<UpdateFanSubTeamRequest>>();
            teams.MapPost("/manage/teams/{id:guid}/logo", FanSubTeamLogoEndpoints.Upload)
                .WithSummary("Upload or replace a team's logo.")
                .Produces<FanSubTeamLogoUploadResponse>(201)
                .Produces<FanSubTeamLogoLimitResponse>(413)
                .Produces(400).Produces(401).Produces(403).Produces(404).Produces(415)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TeamWriteGrant)
                .DisableAntiforgery();
            teams.MapPost("/manage/teams/{id:guid}/logo/remove", FanSubTeamLogoEndpoints.Remove)
                .WithSummary("Remove a team's current logo.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.TeamWriteGrant);
            teams.MapGet("/manage/teams/{id:guid}/logos/{logoId:guid}", FanSubTeamLogoEndpoints.ManagementLogo)
                .WithSummary("Get the current logo for team management.")
                .Produces(200, contentType: "application/octet-stream")
                .Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.TeamWriteGrant);
            MapLifecycle(teams);
        }
    }

    private static void MapLifecycle(RouteGroupBuilder teams)
    {
        const string path = "/manage/teams/{id:guid}";
        teams.MapGet(path + "/lifecycle", async (
                Guid id,
                IVersionedCommands<FanSubTeamDraft> commands,
                CancellationToken cancellationToken) =>
                (await commands.ObserveLifecycle(id, cancellationToken)).ToResult())
            .WithSummary("Read the current version and lifecycle token for a team profile.")
            .Produces<VersionedLifecycleSnapshot>().Produces(401).Produces(403).Produces(404)
            .RequireAuthorization(FanSubModuleNames.TeamWriteGrant);
        teams.MapPost(path + "/delete", async (
                Guid id,
                IVersionedCommands<FanSubTeamDraft> commands,
                CancellationToken cancellationToken) =>
                (await commands.Delete(id, cancellationToken)).ToNoContentResult())
            .WithSummary("Soft-delete a team profile.")
            .Produces(204).Produces(401).Produces(403).Produces(404)
            .RequireAuthorization(FanSubModuleNames.TeamDeleteGrant);
        teams.MapPost(path + "/restore", async (
                Guid id,
                IVersionedCommands<FanSubTeamDraft> commands,
                CancellationToken cancellationToken) =>
                (await commands.Restore(id, cancellationToken)).ToNoContentResult())
            .WithSummary("Restore a deleted team profile.")
            .Produces(204).Produces(401).Produces(403).Produces(404)
            .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant);
        teams.MapPost(path + "/hard/delete", async (
                Guid id,
                IVersionedCommands<FanSubTeamDraft> commands,
                CancellationToken cancellationToken) =>
                (await commands.HardDelete(id, cancellationToken)).ToResult())
            .WithSummary("Permanently delete an unreferenced team profile.")
            .Produces(204).Produces(401).Produces(403).Produces(404).Produces(409)
            .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant);
        teams.MapPost(path + "/delete/observed", async (
                Guid id,
                VersionedLifecycleRequest request,
                IVersionedCommands<FanSubTeamDraft> commands,
                CancellationToken cancellationToken) =>
                (await commands.DeleteObserved(
                    id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
            .WithSummary("Soft-delete a team profile using its observed lifecycle token.")
            .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
            .Produces<VersionedConflictResponse>(409)
            .RequireAuthorization(FanSubModuleNames.TeamDeleteGrant)
            .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
        teams.MapPost(path + "/restore/observed", async (
                Guid id,
                VersionedLifecycleRequest request,
                IVersionedCommands<FanSubTeamDraft> commands,
                CancellationToken cancellationToken) =>
                (await commands.RestoreObserved(
                    id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
            .WithSummary("Restore a team profile using its observed lifecycle token.")
            .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
            .Produces<VersionedConflictResponse>(409)
            .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
            .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
        teams.MapPost(path + "/hard/delete/observed", async (
                Guid id,
                VersionedLifecycleRequest request,
                IVersionedCommands<FanSubTeamDraft> commands,
                CancellationToken cancellationToken) =>
                (await commands.HardDeleteObserved(
                    id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
            .WithSummary("Permanently delete a team profile using its observed lifecycle token.")
            .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
            .Produces<VersionedConflictResponse>(409)
            .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
            .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
    }
}
