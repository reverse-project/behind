using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Filters;
using Behind.FanSub.Common;
using Behind.FanSub.Database.DataTransferObjects;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.FanSub.WebApi.Endpoints;

public static class FanSubGenreRoutesExtensions
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapFanSubGenreEndpoints()
        {
            var genres = application.MapGroup("/fansub").WithTags("Genres");
            genres.MapGet("/genres", FanSubGenreEndpoints.List)
                .WithSummary("List active genres.")
                .Produces<GenresResponse>()
                .RequireAuthorization(FanSubModuleNames.CatalogReadGrant);
            genres.MapGet("/manage/genres", FanSubGenreEndpoints.Manage)
                .WithSummary("List genres for management.")
                .Produces<ManagedGenresResponse>()
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            genres.MapGet("/manage/intellectual-properties/{intellectualPropertyId:guid}/genres",
                    FanSubGenreEndpoints.ListPropertyAssignments)
                .WithSummary("List direct genres assigned to an intellectual property.")
                .Produces<GenreAssignmentsResponse>()
                .Produces(401).Produces(403)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            genres.MapGet("/manage/works/{workId:guid}/genres", FanSubGenreEndpoints.ListWorkAssignments)
                .WithSummary("List direct genres assigned to a work.")
                .Produces<GenreAssignmentsResponse>()
                .Produces(401).Produces(403)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            genres.MapGet("/manage/works/{workId:guid}/genres/effective", FanSubGenreEndpoints.ListEffectiveWorkGenres)
                .WithSummary("List the distinct direct and inherited genres of a work.")
                .Produces<GenresResponse>()
                .Produces(401).Produces(403)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            genres.MapPost("/manage/intellectual-properties/{intellectualPropertyId:guid}/genres/{genreId:guid}",
                    FanSubGenreEndpoints.CreatePropertyAssignment)
                .WithSummary("Assign a genre to an intellectual property.")
                .Produces<VersionedSavedResponse>()
                .Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            genres.MapPost("/manage/works/{workId:guid}/genres/{genreId:guid}",
                    FanSubGenreEndpoints.CreateWorkAssignment)
                .WithSummary("Assign a genre directly to a work.")
                .Produces<VersionedSavedResponse>()
                .Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            MapAssignmentLifecycle<IntellectualPropertyGenreDraft>(
                genres,
                "/manage/intellectual-property-genres");
            MapAssignmentLifecycle<WorkGenreDraft>(
                genres,
                "/manage/work-genres");
            genres.MapPost("/manage/genres", FanSubGenreEndpoints.Create)
                .WithSummary("Create a genre.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<GenreRequest>>();
            genres.MapPost("/manage/genres/{id:guid}", FanSubGenreEndpoints.Update)
                .WithSummary("Save a new version of a genre.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<UpdateGenreRequest>>();
            genres.MapPost("/manage/genres/{id:guid}/delete", FanSubGenreEndpoints.Delete)
                .WithSummary("Soft-delete a genre.")
                .Produces(204).Produces(401).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogDeleteGrant);
            genres.MapPost("/manage/genres/{id:guid}/restore", FanSubGenreEndpoints.Restore)
                .WithSummary("Restore a deleted genre.")
                .Produces(204).Produces(401).Produces(403).Produces(404)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant);
            genres.MapPost("/manage/genres/{id:guid}/hard/delete", FanSubGenreEndpoints.HardDelete)
                .WithSummary("Permanently delete an unreferenced genre.")
                .Produces(204).Produces(401).Produces(403).Produces(404).Produces(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant);
            genres.MapGet("/manage/genres/{id:guid}/lifecycle", async (
                    Guid id,
                    IVersionedCommands<GenreDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.ObserveLifecycle(id, cancellationToken)).ToResult())
                .WithSummary("Read the current version and lifecycle token for a genre.")
                .Produces<VersionedLifecycleSnapshot>().Produces(401).Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.CatalogWriteGrant);
            genres.MapPost("/manage/genres/{id:guid}/delete/observed", async (
                    Guid id,
                    VersionedLifecycleRequest request,
                    IVersionedCommands<GenreDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.DeleteObserved(
                        id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
                .WithSummary("Soft-delete a genre using its observed lifecycle token.")
                .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogDeleteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
            genres.MapPost("/manage/genres/{id:guid}/restore/observed", async (
                    Guid id,
                    VersionedLifecycleRequest request,
                    IVersionedCommands<GenreDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.RestoreObserved(
                        id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
                .WithSummary("Restore a genre using its observed lifecycle token.")
                .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
            genres.MapPost("/manage/genres/{id:guid}/hard/delete/observed", async (
                    Guid id,
                    VersionedLifecycleRequest request,
                    IVersionedCommands<GenreDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.HardDeleteObserved(
                        id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
                .WithSummary("Permanently delete a genre using its observed lifecycle token.")
                .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
        }
    }

    private static void MapAssignmentLifecycle<TDraft>(RouteGroupBuilder genres, string path)
            where TDraft : class
        {
            genres.MapPost(path + "/{id:guid}/delete/observed", async (
                    Guid id,
                    VersionedLifecycleRequest request,
                    IVersionedCommands<TDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.DeleteObserved(
                        id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
                .WithSummary("Soft-delete a genre assignment using its observed lifecycle token.")
                .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.CatalogDeleteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
            genres.MapPost(path + "/{id:guid}/restore/observed", async (
                    Guid id,
                    VersionedLifecycleRequest request,
                    IVersionedCommands<TDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.RestoreObserved(
                        id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
                .WithSummary("Restore a genre assignment using its observed lifecycle token.")
                .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
            genres.MapPost(path + "/{id:guid}/hard/delete/observed", async (
                    Guid id,
                    VersionedLifecycleRequest request,
                    IVersionedCommands<TDraft> commands,
                    CancellationToken cancellationToken) =>
                    (await commands.HardDeleteObserved(
                        id, request.ExpectedVersion, request.ExpectedLifecycleToken, cancellationToken)).ToResult())
                .WithSummary("Permanently delete a genre assignment using its observed lifecycle token.")
                .Produces(204).Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<VersionedLifecycleRequest>>();
    }
}
