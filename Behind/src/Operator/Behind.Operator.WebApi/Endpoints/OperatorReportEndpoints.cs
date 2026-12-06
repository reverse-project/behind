using Behind.Common.WebApi;
using Behind.Common.WebApi.Middleware;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;

namespace Behind.Operator.WebApi.Endpoints;

public static class OperatorReportEndpoints
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapOperatorReportEndpoints()
        {
            application.MapGet("/operator/reports", List)
                .WithSummary("List protected Operator job reports")
                .RequireAuthorization(OperatorModule.ReadGrant)
                .Produces<OperatorReportListResponse>().Produces(401).Produces(403);
            application.MapGet("/operator/reports/{id:guid}", Get)
                .WithSummary("Read a protected Operator job report")
                .RequireAuthorization(OperatorModule.ReadGrant)
                .Produces<OperatorReportResponse>().Produces(401).Produces(403).Produces(404);
        }
    }

    [IgnoreETag]
    public static async Task<IResult> List(HttpContext context, [FromServices] IOperatorReportManagement reports,
        [FromQuery] int? page = null, [FromQuery] int? pageSize = null)
    {
        context.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        return Results.Ok(await reports.List(page, pageSize, context.RequestAborted));
    }

    [IgnoreETag]
    public static async Task<IResult> Get(Guid id, HttpContext context, [FromServices] IOperatorReportManagement reports)
    {
        context.Response.Headers.CacheControl = ManagedListExtensions.NoStore;
        var report = await reports.Get(id, context.RequestAborted);
        return report is null ? Results.NotFound() : Results.Ok(report);
    }
}
