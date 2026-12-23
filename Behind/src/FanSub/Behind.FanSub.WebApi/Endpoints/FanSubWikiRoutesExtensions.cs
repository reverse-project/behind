using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Common.WebApi.Filters;
using Behind.FanSub.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.FanSub.WebApi.Endpoints;

public static class FanSubWikiRoutesExtensions
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapFanSubWikiEndpoints()
        {
            var wiki = application.MapGroup("/fansub").WithTags("Wiki");
            wiki.MapGet("/wiki/pages", FanSubWikiEndpoints.ListPublished)
                .WithSummary("List published wiki pages visible in the public catalog.")
                .Produces<WikiPagesResponse>()
                .Produces(403)
                .RequireAuthorization(FanSubModuleNames.WikiReadGrant);
            wiki.MapGet("/wiki/pages/{id:guid}", FanSubWikiEndpoints.FindPublished)
                .WithSummary("Get a published wiki page visible in the public catalog.")
                .Produces<WikiPageResponse>()
                .Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.WikiReadGrant);

            wiki.MapGet("/manage/wiki/pages", FanSubWikiEndpoints.ManageList)
                .WithSummary("List active or deleted wiki pages for management.")
                .Produces<WikiPagesResponse>()
                .Produces(403)
                .RequireAuthorization(FanSubModuleNames.WikiWriteGrant);
            wiki.MapGet("/manage/wiki/pages/{id:guid}", FanSubWikiEndpoints.ManageFind)
                .WithSummary("Get an active wiki page for management.")
                .Produces<WikiPageResponse>()
                .Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.WikiWriteGrant);
            wiki.MapGet("/manage/wiki/catalog/properties", FanSubWikiEndpoints.ListPropertyChoices)
                .WithSummary("Search active series or franchises for wiki associations.")
                .Produces<WikiPropertyChoicesResponse>().Produces(403)
                .RequireAuthorization(FanSubModuleNames.WikiWriteGrant);
            wiki.MapGet("/manage/wiki/catalog/properties/{id:guid}", FanSubWikiEndpoints.FindPropertyChoice)
                .WithSummary("Resolve an active series or franchise for a wiki association.")
                .Produces<WikiPropertyChoice>().Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.WikiWriteGrant);
            wiki.MapGet("/manage/wiki/catalog/works", FanSubWikiEndpoints.ListWorkChoices)
                .WithSummary("Search active works for wiki associations.")
                .Produces<WikiWorkChoicesResponse>().Produces(403)
                .RequireAuthorization(FanSubModuleNames.WikiWriteGrant);
            wiki.MapGet("/manage/wiki/catalog/works/{id:guid}", FanSubWikiEndpoints.FindWorkChoice)
                .WithSummary("Resolve an active work for a wiki association.")
                .Produces<WikiWorkChoice>().Produces(403).Produces(404)
                .RequireAuthorization(FanSubModuleNames.WikiWriteGrant);
            wiki.MapPost("/manage/wiki/pages", FanSubWikiEndpoints.Create)
                .WithSummary("Create a draft wiki page.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.WikiWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<CreateWikiPageRequest>>();
            wiki.MapPost("/manage/wiki/pages/{id:guid}", FanSubWikiEndpoints.Update)
                .WithSummary("Save a new exact-version wiki page draft.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.WikiWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<UpdateWikiPageRequest>>();
            wiki.MapPost("/manage/wiki/pages/{id:guid}/publish", FanSubWikiEndpoints.Publish)
                .WithSummary("Publish the exact observed draft version of a wiki page.")
                .Produces<VersionedSavedResponse>()
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.WikiWriteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<PublishWikiPageRequest>>();
            wiki.MapPost("/manage/wiki/pages/{id:guid}/delete/versioned", FanSubWikiEndpoints.DeleteVersioned)
                .WithSummary("Soft-delete a wiki page at its observed version.")
                .Produces(StatusCodes.Status204NoContent)
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.WikiDeleteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<WikiPageLifecycleRequest>>();
            wiki.MapPost("/manage/wiki/pages/{id:guid}/restore/versioned", FanSubWikiEndpoints.RestoreVersioned)
                .WithSummary("Restore a wiki page at its observed version.")
                .Produces(StatusCodes.Status204NoContent)
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<WikiPageLifecycleRequest>>();
            wiki.MapPost("/manage/wiki/pages/{id:guid}/hard/delete/versioned", FanSubWikiEndpoints.HardDeleteVersioned)
                .WithSummary("Permanently delete a soft-deleted wiki page at its observed version.")
                .Produces(StatusCodes.Status204NoContent)
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<WikiPageLifecycleRequest>>();
            wiki.MapPost("/manage/wiki/pages/{id:guid}/delete/observed", FanSubWikiEndpoints.DeleteObserved)
                .WithSummary("Soft-delete a wiki page using its observed lifecycle token.")
                .Produces(StatusCodes.Status204NoContent)
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(FanSubModuleNames.WikiDeleteGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<WikiPageObservedLifecycleRequest>>();
            wiki.MapPost("/manage/wiki/pages/{id:guid}/restore/observed", FanSubWikiEndpoints.RestoreObserved)
                .WithSummary("Restore a wiki page using its observed lifecycle token.")
                .Produces(StatusCodes.Status204NoContent)
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<WikiPageObservedLifecycleRequest>>();
            wiki.MapPost("/manage/wiki/pages/{id:guid}/hard/delete/observed", FanSubWikiEndpoints.HardDeleteObserved)
                .WithSummary("Permanently delete a wiki page using its observed lifecycle token.")
                .Produces(StatusCodes.Status204NoContent)
                .Produces(400).Produces(401).Produces(403).Produces(404)
                .Produces<VersionedConflictResponse>(409)
                .RequireAuthorization(ManagedListExtensions.DeletedRecordsGrant)
                .AddEndpointFilter<DataAnnotationValidationFilter<WikiPageObservedLifecycleRequest>>();
        }
    }
}
