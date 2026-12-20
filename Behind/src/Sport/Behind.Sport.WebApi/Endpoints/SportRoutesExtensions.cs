using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Filters;
using Behind.Common.WebApi.Infrastructure.Localization;
using Behind.Sport.Common;
using Behind.Sport.Database;
using Behind.Sport.Domain;
using Behind.Sport.Domain.BusinessLogicAdapters;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Behind.Sport.WebApi.Endpoints;

public static class SportRoutesExtensions
{
    private const string Root = "/sport";

    extension(IEndpointRouteBuilder application)
    {
        public void MapSportEndpoints()
        {
            application.MapSportImages();
            application.MapResource<DisciplineRequest, DisciplineDraft, DisciplineListing, DisciplineListingResponse>(
                "disciplines",
                static request => request.ToDraft(),
                static listing => listing.ToResponse());
            application.MapResource<PositionRequest, PositionDraft, PositionListing, PositionListingResponse>(
                "positions",
                static request => request.ToDraft(),
                static listing => listing.ToResponse());
            application.MapResource<StatTypeRequest, StatTypeDraft, StatTypeListing, StatTypeListingResponse>(
                "stat-types",
                static request => request.ToDraft(),
                static listing => listing.ToResponse());
            application.MapResource<SeasonRequest, SeasonDraft, SeasonListing, SeasonListingResponse>(
                "seasons",
                static request => request.ToDraft(),
                static listing => listing.ToResponse());
            application.MapResource<TeamRequest, TeamDraft, TeamListing, TeamListingResponse>(
                "teams",
                static request => request.ToDraft(),
                static listing => listing.ToResponse());
            application.MapPlayers();
            application.MapResource<PlayerSeasonRequest, PlayerSeasonDraft, PlayerSeasonListing, PlayerSeasonListingResponse>(
                "player-seasons",
                static request => request.ToDraft(),
                static listing => listing.ToResponse());
            application.MapResource<StatRequest, StatDraft, StatListing, StatListingResponse>(
                "stats",
                static request => request.ToDraft(),
                static listing => listing.ToResponse());
            application.MapDetails();
        }

        private void MapResource<TRequest, TDraft, TListing, TResponse>(
            string name,
            Func<TRequest, TDraft> toDraft,
            Func<TListing, TResponse> toResponse)
            where TRequest : class
            where TDraft : class, IDraft<TDraft>
        {
            var path = $"{Root}/{name}";

            application.MapGet(path, (
                    HttpContext httpContext,
                    IListingQueries<TListing> queries,
                    IAuthorizationService authorization,
                    [AsParameters] SportListQuery query) =>
                    ResourceEndpoints.List(httpContext, queries, authorization, query, toResponse))
                .Produces<SportListResponse<TResponse>>()
                .Produces(400)
                .Produces(500);

            application.MapResourceActions<TRequest, TDraft, TListing, TResponse>(path, toDraft, toResponse);
        }

        private void MapPlayers()
        {
            var path = $"{Root}/players";

            application.MapGet(path, ResourceEndpoints.ListPlayers)
                .Produces<SportListResponse<PlayerPublicListing>>()
                .Produces(400)
                .Produces(500);

            application.MapResourceActions<PlayerRequest, PlayerDraft, PlayerListing, PlayerListingResponse>(
                path,
                static request => request.ToDraft(),
                static listing => listing.ToResponse());
        }

        private void MapResourceActions<TRequest, TDraft, TListing, TResponse>(
            string path,
            Func<TRequest, TDraft> toDraft,
            Func<TListing, TResponse> toResponse)
            where TRequest : class
            where TDraft : class, IDraft<TDraft>
        {
            application.MapGet($"{path}/manage", (
                    HttpContext httpContext,
                    IListingQueries<TListing> queries,
                    IAuthorizationService authorization,
                    [AsParameters] SportListQuery query) =>
                    ResourceEndpoints.Manage(httpContext, queries, authorization, query, toResponse))
                .RequireAuthorization(SportModuleNames.ReadGrant)
                .Produces<SportListResponse<TResponse>>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(500);

            application.MapPost(path, (
                    TRequest request,
                    HttpContext httpContext,
                    IVersionedCommands<TDraft> commands,
                    [FromServices] ISportContext? context = null,
                    [FromServices] LocaleCatalog? locales = null) =>
                    ResourceEndpoints.Create(request, httpContext, commands, toDraft, context, locales))
                .RequireAuthorization(SportModuleNames.WriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<TRequest>>()
                .Produces<VersionedSavedResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .Produces(500);

            application.MapPost($"{path}/{{id:guid}}", (
                    Guid id,
                    TRequest request,
                    HttpContext httpContext,
                    IVersionedCommands<TDraft> commands,
                    [FromServices] ISportContext? context = null,
                    [FromServices] LocaleCatalog? locales = null) =>
                    ResourceEndpoints.Update(id, request, httpContext, commands, toDraft, context, locales))
                .RequireAuthorization(SportModuleNames.WriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<TRequest>>()
                .Produces<VersionedSavedResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .Produces(500);

            application.MapPost($"{path}/{{id:guid}}/delete", ResourceEndpoints.Delete<TDraft>)
                .RequireAuthorization(SportModuleNames.DeleteGrant)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost($"{path}/{{id:guid}}/restore", ResourceEndpoints.Restore<TDraft>)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(500);

            application.MapPost($"{path}/{{id:guid}}/hard/delete", ResourceEndpoints.HardDelete<TDraft>)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .Produces(204)
                .Produces(401)
                .Produces(403)
                .Produces(404)
                .Produces(409)
                .Produces(500);
        }

        private void MapSportImages()
        {
            application.MapGet($"{Root}/teams/images/{{id:guid}}", SportImageEndpoints.GetTeamLogo)
                .Produces(200)
                .Produces(404)
                .Produces(500);

            application.MapGet($"{Root}/players/images/{{id:guid}}", SportImageEndpoints.GetPlayerPicture)
                .Produces(200)
                .Produces(404)
                .Produces(500);

            application.MapPost($"{Root}/teams/images", SportImageEndpoints.UploadTeamLogo)
                .RequireAuthorization(SportModuleNames.WriteGrant)
                .DisableAntiforgery()
                .Produces<ImageUploadResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces<ImageLimitResponse>(413)
                .Produces(415)
                .Produces(500);

            application.MapPost($"{Root}/players/images", SportImageEndpoints.UploadPlayerPicture)
                .RequireAuthorization(SportModuleNames.WriteGrant)
                .DisableAntiforgery()
                .Produces<ImageUploadResponse>()
                .Produces(400)
                .Produces(401)
                .Produces(403)
                .Produces<ImageLimitResponse>(413)
                .Produces(415)
                .Produces(500);
        }

        private void MapDetails()
        {
            application.MapGet($"{Root}/disciplines/{{id:guid}}", DetailEndpoints.Discipline)
                .Produces<DisciplineDetailResponse>()
                .Produces(404)
                .Produces(500);

            application.MapGet($"{Root}/teams/{{id:guid}}", DetailEndpoints.Team)
                .Produces<TeamDetailResponse>()
                .Produces(404)
                .Produces(500);

            application.MapGet($"{Root}/players/{{id:guid}}", DetailEndpoints.Player)
                .Produces<PlayerDetailResponse>()
                .Produces(404)
                .Produces(500);

            application.MapGet($"{Root}/seasons/{{id:guid}}", DetailEndpoints.Season)
                .Produces<SeasonDetailResponse>()
                .Produces(404)
                .Produces(500);

            application.MapGet($"{Root}/leaderboards/{{seasonId:guid}}", DetailEndpoints.Leaderboards)
                .Produces<SeasonLeaderboardsResponse>()
                .Produces(404)
                .Produces(500);

            application.MapGet($"{Root}/leaderboards/{{seasonId:guid}}/{{statTypeId:guid}}", DetailEndpoints.Leaderboard)
                .Produces<LeaderboardResponse>()
                .Produces(404)
                .Produces(500);
        }
    }
}
