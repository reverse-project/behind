using Behind.Common;
using Behind.Common.WebApi.Infrastructure.Localization;
using Behind.Core.Common.Configuration;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace Behind.Core.WebApi.Endpoints;

public static partial class AboutEndpoints
{
    public static IResult Get(IConfiguration configuration) =>
        Results.Json(
            AboutResponse.Current with
            {
                Title = configuration.SiteSetting(nameof(Site.Title)).Match(
                    () => AboutResponse.ProductName,
                    title => title is { Length: > 0 } ? title : AboutResponse.ProductName),
                Copyright = configuration.SiteSetting(nameof(Site.Copyright)).GetOrElse(string.Empty),
                DefaultLocale = configuration.SiteSetting(nameof(Site.DefaultLocale)).Match(
                    () => LocaleCatalog.Fallback,
                    locale => locale is { Length: > 0 } ? locale : LocaleCatalog.Fallback)
            }
        );
}
