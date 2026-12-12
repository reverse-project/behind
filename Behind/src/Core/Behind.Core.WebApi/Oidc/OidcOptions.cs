using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Behind.Core.WebApi.Oidc;

public sealed class OidcOptions(OidcProviderCatalog catalog, IConfiguration configuration)
    : IConfigureNamedOptions<OpenIdConnectOptions>
{
    private readonly Uri frontend = OidcExtensions.Frontend(configuration);

    public void Configure(OpenIdConnectOptions options) => Configure(Options.DefaultName, options);

    public void Configure(string? name, OpenIdConnectOptions options)
    {
        var provider = catalog.Providers.SingleOrDefault(item => OidcProviderCatalog.Scheme(item.Id) == name);
        if (provider is not null)
        {
            OidcExtensions.Configure(options, provider, catalog.Configuration, frontend);
        }
    }
}
