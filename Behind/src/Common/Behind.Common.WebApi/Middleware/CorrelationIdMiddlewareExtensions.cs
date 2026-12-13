using Behind.Common;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Behind.Common.WebApi.Middleware;

public static class CorrelationIdMiddlewareExtensions
{
    extension(IApplicationBuilder app)
    {
        public IApplicationBuilder UseCorrelationId(Option<CorrelationIdOptions> options = default) =>
            app.UseMiddleware<CorrelationIdMiddleware>(options.GetOrElse(CorrelationIdOptions.Default));
    }

    extension(HttpContext context)
    {
        public Option<string> CorrelationId => context.Features.Get<CorrelationIdFeature>()
            .ToOption()
            .Map(feature => feature.CorrelationId);
    }
}
