using Behind.Common.WebApi.Filters;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Behind.Core.WebApi.Endpoints;

public static partial class ContentLocaleEndpoints
{
    extension(IEndpointRouteBuilder application)
    {
        public void MapContentLocaleEndpoints()
        {
            application.MapGet("/content-locales", List);
            application.MapGet("/content-locales/{entityType}/{id:guid}", Get).RequireAuthorization();
            application.MapPost("/content-locales", Save).RequireAuthorization()
                .AddEndpointFilter<DataAnnotationValidationFilter<ContentLocaleSaveRequest>>();
            application.MapPost("/content-locales/query", Query).RequireAuthorization();
        }
    }
}
