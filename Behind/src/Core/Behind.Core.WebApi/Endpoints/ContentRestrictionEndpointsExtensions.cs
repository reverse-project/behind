using Behind.Common.WebApi.Filters;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.Core.WebApi.Endpoints;

public static partial class ContentRestrictionEndpoints
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapContentRestrictionEndpoints()
        {
            application.MapGet("/content-restrictions/{entityType}/{id:guid}", Get).RequireAuthorization();
            application.MapPost("/content-restrictions", Save).RequireAuthorization()
                .AddEndpointFilter<DataAnnotationValidationFilter<ContentRestrictionSaveRequest>>();
        }
    }
}
