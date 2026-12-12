using Behind.Common;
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
    private Option<OidcConfiguration> current;
    private string[] registered = [];

    private void Synchronize()
    {
        var configuration = catalog.Configuration;
        var unchanged = current.Match(
            () => false,
            accepted => ReferenceEquals(accepted, configuration));
        if (unchanged)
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

    public override Task<IEnumerable<AuthenticationScheme>> GetAllSchemesAsync()
    {
        lock (gate)
        {
            Synchronize();
            return base.GetAllSchemesAsync();
        }
    }

    public override Task<IEnumerable<AuthenticationScheme>> GetRequestHandlerSchemesAsync()
    {
        lock (gate)
        {
            Synchronize();
            return base.GetRequestHandlerSchemesAsync();
        }
    }

    public override Task<AuthenticationScheme?> GetSchemeAsync(string name)
    {
        lock (gate)
        {
            Synchronize();
            return base.GetSchemeAsync(name);
        }
    }
}
