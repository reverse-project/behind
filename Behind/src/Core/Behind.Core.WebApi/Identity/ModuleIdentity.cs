using Behind.Common;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.Domain;
using Behind.Core.WebApi.Endpoints;
using Microsoft.AspNetCore.Http;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Identity;

public sealed class ModuleIdentity(ISessionQueries sessions) : IModuleIdentity
{
    public async Task<Option<Guid>> UserId(HttpContext httpContext) =>
        (await httpContext.FindCurrentSession(sessions)).Match(
            () => None,
            session => Some(session.UserId));
}
