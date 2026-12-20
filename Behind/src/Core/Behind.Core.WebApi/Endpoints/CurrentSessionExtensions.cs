using Behind.Common;
using Behind.Core.Database;
using Behind.Core.Domain;
using Behind.Core.WebApi.Middleware;
using Microsoft.AspNetCore.Http;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Endpoints;

public static class CurrentSessionExtensions
{
    extension(HttpContext httpContext)
    {
        public async Task<Option<CurrentSession>> FindCurrentSession(ISessionQueries sessionQueries) =>
            await httpContext.User.SessionId.Match(
                () => Task.FromResult<Option<CurrentSession>>(None),
                async sessionId =>
                {
                    var found = await sessionQueries.TryFindByIdWithUserId(sessionId, httpContext.RequestAborted);

                    if (found.IsNone() || found.Match(() => false, result => result.Session is not ValidSession))
                    {
                        return None;
                    }

                    var result = found.Match(() => throw new InvalidOperationException(), value => value);
                    var valid = (ValidSession)result.Session;
                    if (valid.FamilyPrimaryUser == None && valid.FamilyManagerUser == None)
                    {
                        return Some(new CurrentSession(
                            sessionId, result.UserId, valid.Impersonator != None));
                    }

                    return (await sessionQueries.TryFindActor(sessionId, httpContext.RequestAborted))
                        .Map(actor => new CurrentSession(
                            sessionId,
                            result.UserId,
                            valid.Impersonator != None,
                            actor.FamilyPrimaryUserId,
                            actor.FamilyManagerUserId));
                });
    }
}
