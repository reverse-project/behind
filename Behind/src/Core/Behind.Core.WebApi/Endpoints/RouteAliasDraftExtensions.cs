using Behind.Common;
using Behind.Core.Database;
using Behind.Core.Domain;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Endpoints;

public static class RouteAliasDraftExtensions
{
    extension(RouteAliasEndpoints.SaveRouteAliasRequest request)
    {
        public Option<IRouteAliasCommands.RouteAliasDraft> ToDraft()
        {
            var target = request.Target.Trim().ToOption();

            return request.Alias.ToOption().ToSlug(RouteAlias.MaxAliasLength).Bind(alias =>
                target.IsValidRouteTarget
                    ? Some(new IRouteAliasCommands.RouteAliasDraft(alias, target.GetOrElse(string.Empty)))
                    : None);
        }
    }
}
