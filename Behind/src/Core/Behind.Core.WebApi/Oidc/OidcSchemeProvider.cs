using Behind.Core.Common.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.Extensions.Options;

namespace Behind.Core.WebApi.Oidc;

public sealed class OidcSchemeProvider(
    IOptions<AuthenticationOptions> options,
    OidcProviderCatalog catalog,
    IOptionsMonitorCache<OpenIdConnectOptions> cache) : AuthenticationSchemeProvider(options)
{
    private readonly object gate = new();
    private OidcConfiguration? current;
    private string[] registered = [];

    private void Synchronize()
    {
        lock (gate)
        {
            var configuration = catalog.Configuration;
            if (ReferenceEquals(current, configuration))
            {
                return;
            }

            RemoveScheme(OidcExtensions.TemplateScheme);
            foreach (var name in registered)
            {
                RemoveScheme(name);
                cache.TryRemove(name);
            }
            registered = configuration.Providers.Where(provider => provider.Enabled)
                .Select(provider => OidcProviderCatalog.Scheme(provider.Id)).ToArray();
            foreach (var name in registered)
            {
                cache.TryRemove(name);
                AddScheme(new AuthenticationScheme(name, null, typeof(OpenIdConnectHandler)));
            }
            current = configuration;
        }
    }

    public override Task<IEnumerable<AuthenticationScheme>> GetAllSchemesAsync()
    {
        Synchronize();
        return base.GetAllSchemesAsync();
    }

    public override Task<IEnumerable<AuthenticationScheme>> GetRequestHandlerSchemesAsync()
    {
        Synchronize();
        return base.GetRequestHandlerSchemesAsync();
    }

    public override Task<AuthenticationScheme?> GetSchemeAsync(string name)
    {
        Synchronize();
        return base.GetSchemeAsync(name);
    }
}
