using Behind.Common;
using Behind.Core.Common.Configuration;
using Microsoft.Extensions.Configuration;

namespace Behind.Core.WebApi.Endpoints;

public static partial class AboutEndpoints
{
    extension(IConfiguration configuration)
    {
        private Option<string> SiteSetting(string name) =>
            configuration
                .GetSection(FrontendConfiguration.SectionName)
                .GetSection(nameof(FrontendConfiguration.Site))
                .GetValue<string>(name).ToOption();
    }
}
