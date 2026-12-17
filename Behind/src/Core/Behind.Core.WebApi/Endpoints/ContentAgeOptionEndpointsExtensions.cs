using Behind.Common.WebApi.Filters;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.Core.WebApi.Endpoints;

public static partial class ContentAgeOptionEndpoints
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapContentAgeOptionEndpoints()
        {
            application.MapGet("/content-age-options", ListAuthorized).RequireAuthorization();
            application.MapPost("/content-age-options", Create).RequireAuthorization("ContentAge.Manage")
                .AddEndpointFilter<DataAnnotationValidationFilter<CreateRequest>>();
            var group = application.MapGroup("/content-age-options").RequireAuthorization("ContentAge.Manage");
            group.MapPost("/{id:guid}/update", Update);
            group.MapPost("/{id:guid}/delete", Delete);
            group.MapPost("/{id:guid}/restore", Restore).RequireAuthorization("RawDatabase.Manage");
            group.MapPost("/{id:guid}/hard/delete", HardDelete).RequireAuthorization("RawDatabase.Manage");
        }
    }
}
