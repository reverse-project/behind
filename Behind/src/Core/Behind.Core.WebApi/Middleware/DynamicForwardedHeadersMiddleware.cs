using Behind.Common;
using Behind.Core.WebApi.Settings;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace Behind.Core.WebApi.Middleware;

public sealed class DynamicForwardedHeadersMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context, IOptionsMonitor<ForwardedHeadersPolicy> policy)
    {
        var current = policy.CurrentValue;
        var peer = context.Connection.RemoteIpAddress;
        if (context.Request.Headers.TryGetValue("X-Forwarded-For", out var chain))
        {
            current.Resolve(peer.ToOption(), chain).Match(
                () => { },
                client =>
                {
                    context.Connection.RemoteIpAddress = client;
                    context.Connection.RemotePort = 0;
                });
        }

        if (context.Request.Headers.TryGetValue("X-Forwarded-Proto", out var forwardedProto))
        {
            current.ResolveScheme(peer.ToOption(), forwardedProto)
                .Match(() => { }, scheme => context.Request.Scheme = scheme);
        }

        return next(context);
    }
}
