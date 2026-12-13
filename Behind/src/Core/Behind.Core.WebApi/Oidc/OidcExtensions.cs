using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Behind.Common;
using Behind.Common.Configuration;
using static Behind.Common.FunctionalExtensions;
using Behind.Core.Common.Configuration;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace Behind.Core.WebApi.Oidc;

public static class OidcExtensions
{
    internal const string FlowId = "Behind.Oidc.Flow";
    internal const string Proof = "Behind.Oidc.Proof";
    internal const string FrontendAuthority = "Behind.Oidc.FrontendAuthority";
    internal const string ConfigurationHash = "Behind.Oidc.Configuration";
    internal const string CookieScheme = "Behind.Oidc.Unused";
    internal const string TemplateScheme = "Behind.Oidc.Template";

    extension(WebApplicationBuilder builder)
    {
        public WebApplicationBuilder AddOidc()
        {
            OidcConfiguration Bind(IConfiguration configuration)
            {
                var oidc = configuration.GetSection(OidcConfiguration.SectionName).Get<OidcConfiguration>() ?? new();
                var catalog = new OidcProviderCatalog(oidc);
                if (catalog.Providers.Count != 0)
                {
                    _ = Frontend(configuration);
                }
                return oidc;
            }

            _ = Bind(builder.Configuration);
            builder.Services.AddReloadableOptions<OidcConfiguration>(Bind);
            builder.Services.AddSingleton(services =>
            {
                var configuration = services.GetRequiredService<IOptionsMonitor<OidcConfiguration>>();
                return new OidcProviderCatalog(configuration.CurrentValue,
                    Some(services.GetRequiredService<IOptionsMonitor<AccountsConfiguration>>()),
                    Some(configuration));
            });
            builder.Services.AddSingleton<OidcTicketStore>();
            builder.Services.AddScoped<IOidcSignInService, OidcSignInService>();
            builder.Services.AddScoped<Behind.Core.Database.IOidcAccountStore, Behind.Core.Database.OidcAccountStore>();
            builder.Services.AddAuthentication().AddCookie(CookieScheme)
                .AddOpenIdConnect(TemplateScheme, _ => { });
            builder.Services.AddSingleton<IConfigureOptions<OpenIdConnectOptions>, OidcOptions>();
            builder.Services.AddSingleton<IAuthenticationSchemeProvider, OidcSchemeProvider>();
            return builder;
        }
    }

    internal static Uri Frontend(IConfiguration configuration)
    {
        var frontend = configuration.FrontendUri().Match(
            () => throw new InvalidOperationException("OIDC requires a valid Frontend:Url."),
            value => value);
        if (frontend.Scheme != "https")
        {
            throw new InvalidOperationException("OIDC requires an HTTPS Frontend:Url for browser-bound cookies.");
        }
        return frontend;
    }

    internal static string Hash(OidcProviderConfiguration provider) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(provider))));

    internal static void Configure(OpenIdConnectOptions options, OidcProviderConfiguration provider,
        OidcConfiguration configuration, IConfiguration frontendConfiguration)
    {
        Uri Frontend() => OidcExtensions.Frontend(frontendConfiguration);

        options.SignInScheme = CookieScheme;
        options.Authority = provider.Authority;
        options.ClientId = provider.ClientId;
        options.ClientSecret = provider.ClientSecret;
        options.CallbackPath = OidcProviderCatalog.CallbackPath(provider.Id);
        options.ResponseType = OpenIdConnectResponseType.Code;
        options.UsePkce = true;
        options.MapInboundClaims = false;
        options.ClaimActions.Remove("iss");
        options.SaveTokens = false;
        options.RemoteAuthenticationTimeout = configuration.AuthenticationTimeout;
        options.Scope.Clear();
        foreach (var scope in provider.Scopes)
        {
            options.Scope.Add(scope);
        }

        options.Events = new OpenIdConnectEvents
        {
            OnRedirectToIdentityProvider = context =>
            {
                context.Properties.Items[ConfigurationHash] = Hash(provider);
                context.Properties.Items[FrontendAuthority] = Frontend().Authority;
                return Task.CompletedTask;
            },
            OnTicketReceived = context =>
            {
                var accounts = context.HttpContext.RequestServices.GetRequiredService<IOptions<AccountsConfiguration>>();
                var security = context.HttpContext.RequestServices.GetRequiredService<IOptions<SecurityConfiguration>>();
                var currentOption = context.HttpContext.RequestServices.GetRequiredService<OidcProviderCatalog>().Find(provider.Id);
                if (!currentOption.Match(() => false, current => Hash(current) == Hash(provider))
                    || !accounts.Value.SignIn || !security.Value.Jwt.Match(() => false, _ => true)
                    || context.Principal is null || context.Properties is null
                    || !context.Properties.Items.TryGetValue(ConfigurationHash, out var hash) || hash != Hash(provider)
                    || !context.Properties.Items.TryGetValue(FlowId, out var flow) || flow is null
                    || !context.Properties.Items.TryGetValue(Proof, out var proof) || proof is null
                    || context.Request.Cookies[CookieName(flow)] != proof)
                {
                    Reject(context.HttpContext, Frontend(), provider.Id,
                        "unavailable sign-in or lost browser binding");
                    context.HandleResponse();
                    return Task.CompletedTask;
                }

                var current = currentOption.Match(
                    () => throw new InvalidOperationException("The OIDC provider disappeared during ticket validation."),
                    value => value);
                var frontend = Frontend();
                if (!context.Properties.Items.TryGetValue(FrontendAuthority, out var frontendAuthority)
                    || !string.Equals(frontendAuthority, frontend.Authority, StringComparison.OrdinalIgnoreCase))
                {
                    Reject(context.HttpContext, frontend, provider.Id, "frontend host changed");
                    context.HandleResponse();
                    return Task.CompletedTask;
                }

                var store = context.HttpContext.RequestServices.GetRequiredService<OidcTicketStore>();
                string ticket;
                try
                {
                    ticket = store.Issue(OidcIdentity.FromPrincipal(current, context.Principal), flow, proof, Hash(current));
                }
                catch (Exception exception) when (exception is JsonException or InvalidOperationException)
                {
                    Reject(context.HttpContext, frontend, provider.Id, exception.GetType().Name);
                    context.HandleResponse();
                    return Task.CompletedTask;
                }
                context.Response.Headers.CacheControl = "no-store";
                context.Response.Headers["Referrer-Policy"] = "no-referrer";
                context.Response.Redirect(frontend.ToFrontendLink("/signin",
                    [new KeyValuePair<string, string?>("oidc", ticket)]));
                context.HandleResponse();
                return Task.CompletedTask;
            },
            OnRemoteFailure = context =>
            {
                Reject(context.HttpContext, Frontend(), provider.Id,
                    context.Failure?.GetType().Name.ToOption() ?? None);
                context.HandleResponse();
                return Task.CompletedTask;
            }
        };
    }

    private static void Reject(HttpContext context, Uri frontend, string providerId, Option<string> reason)
    {
        context.RequestServices.GetRequiredService<ILogger<OidcTicketStore>>()
            .LogWarning("OIDC provider {ProviderId} sign-in failed ({Reason})", providerId,
                reason.GetOrElse("unspecified"));
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Redirect(frontend.ToFrontendLink("/signin",
            [new KeyValuePair<string, string?>("oidcError", "failed")]));
    }

    public static string CookieName(string flow) => $"Behind.Oidc.Flow.{flow}";

    public static CookieOptions BrowserCookie(TimeSpan lifetime) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = SameSiteMode.None,
        Path = "/sign/in/oidc",
        MaxAge = lifetime,
        IsEssential = true
    };
}
