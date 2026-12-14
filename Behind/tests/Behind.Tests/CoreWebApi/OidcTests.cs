using System.Security.Claims;
using Behind.Core.Common.Configuration;
using Behind.Core.WebApi.Oidc;
using Behind.Tests.Helpers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace Behind.Tests.CoreWebApi;

public sealed class OidcTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 16, 10, 0, 0, TimeSpan.Zero);
    private static OidcProviderConfiguration Provider => new()
    {
        Id = "company", DisplayName = "Company", Authority = "https://id.example.test", ClientId = "behind"
    };
    private static OidcIdentity Identity => new("company", "https://id.example.test", "subject", None, false, None, []);

    [Fact]
    public void ConfigurationBindsMultipleProvidersAndRoleMappings()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Security:Oidc:Providers:0:Id"] = "first",
            ["Security:Oidc:Providers:0:RoleMappings:editors:0"] = "Editor",
            ["Security:Oidc:Providers:0:LinkByVerifiedEmail"] = "true",
            ["Security:Oidc:Providers:1:Id"] = "second",
            ["Security:Oidc:Providers:1:AutoCreateRoles"] = "true"
        }).Build().GetSection(OidcConfiguration.SectionName).Get<OidcConfiguration>()!;

        Assert.Equal(2, configuration.Providers.Length);
        Assert.Equal(["Editor"], configuration.Providers[0].RoleMappings["editors"]);
        Assert.False(configuration.Providers[0].RoleMappings.ContainsKey("EDITORS"));
        Assert.True(configuration.Providers[0].LinkByVerifiedEmail);
        Assert.True(configuration.Providers[1].AutoCreateRoles);
        Assert.Equal(TimeSpan.FromMinutes(2), configuration.TicketLifetime);
    }

    [Fact]
    public void CatalogExcludesDisabledProvidersAndRejectsDuplicateIds()
    {
        Assert.Single(new OidcProviderCatalog(new()
        {
            Providers = [Provider, Provider with { Id = "disabled", Enabled = false }]
        }).Providers);
        Assert.Throws<OptionsValidationException>(() => new OidcProviderCatalog(new()
        {
            Providers = [Provider, Provider with { Id = "COMPANY" }]
        }));
        Assert.Throws<OptionsValidationException>(() => new OidcProviderCatalog(new()
        {
            Providers = [Provider with { Id = "Unused" }]
        }));
    }

    [Theory]
    [InlineData("http://id.example.test")]
    [InlineData("https://user:password@id.example.test")]
    [InlineData("https://id.example.test?query=1")]
    public void CatalogRequiresSecureAuthority(string authority)
    {
        Assert.Throws<OptionsValidationException>(() => new OidcProviderCatalog(new()
        {
            Providers = [Provider with { Authority = authority }]
        }));
    }

    [Fact]
    public void RegisteredSchemesUseCodePkceAndNeverPersistProviderTokens()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Frontend:Url"] = "https://behind.example.test/",
            ["Security:Oidc:Providers:0:Id"] = "first",
            ["Security:Oidc:Providers:0:DisplayName"] = "First",
            ["Security:Oidc:Providers:0:Authority"] = "https://first.example.test",
            ["Security:Oidc:Providers:0:ClientId"] = "behind",
            ["Security:Oidc:Providers:1:Id"] = "second",
            ["Security:Oidc:Providers:1:DisplayName"] = "Second",
            ["Security:Oidc:Providers:1:Authority"] = "https://second.example.test",
            ["Security:Oidc:Providers:1:ClientId"] = "behind"
        });
        builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.AddOidc();
        using var services = builder.Services.BuildServiceProvider();
        var options = services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>();
        foreach (var id in new[] { "first", "second" })
        {
            var provider = options.Get(OidcProviderCatalog.Scheme(id));
            Assert.Equal("code", provider.ResponseType);
            Assert.True(provider.UsePkce);
            Assert.True(provider.RequireHttpsMetadata);
            Assert.False(provider.MapInboundClaims);
            Assert.False(provider.SaveTokens);
            Assert.Equal(OidcProviderCatalog.CallbackPath(id), provider.CallbackPath.Value);
            Assert.True(provider.ProtocolValidator.RequireNonce);
            Assert.Contains("openid", provider.Scope);
        }
    }

    [Fact]
    public async Task ProvidersAndOptionsReloadWithoutRestartAndInvalidSettingsAreRejected()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Frontend:Url"] = "https://behind.example.test/"
        });
        builder.Services.AddSingleton<IDataProtectionProvider>(new EphemeralDataProtectionProvider());
        builder.AddOidc();
        await using var services = builder.Services.BuildServiceProvider();
        var catalog = services.GetRequiredService<OidcProviderCatalog>();
        var schemes = services.GetRequiredService<IAuthenticationSchemeProvider>();
        var options = services.GetRequiredService<IOptionsMonitor<OpenIdConnectOptions>>();
        Assert.Empty(catalog.Providers);
        Assert.Null(await schemes.GetSchemeAsync(OidcProviderCatalog.Scheme("company")));

        builder.Configuration["Security:Oidc:Providers:0:Id"] = "company";
        builder.Configuration["Security:Oidc:Providers:0:DisplayName"] = "Company";
        builder.Configuration["Security:Oidc:Providers:0:Authority"] = "https://id.example.test";
        builder.Configuration["Security:Oidc:Providers:0:ClientId"] = "first";
        ((IConfigurationRoot)builder.Configuration).Reload();
        Assert.NotNull(await schemes.GetSchemeAsync(OidcProviderCatalog.Scheme("company")));
        Assert.Contains(await schemes.GetRequestHandlerSchemesAsync(),
            scheme => scheme.Name == OidcProviderCatalog.Scheme("company"));
        Assert.Equal("first", options.Get(OidcProviderCatalog.Scheme("company")).ClientId);

        builder.Configuration["Security:Oidc:Providers:0:ClientId"] = "second";
        builder.Configuration["Security:Oidc:TicketLifetime"] = "00:05:00";
        ((IConfigurationRoot)builder.Configuration).Reload();
        Assert.NotNull(await schemes.GetSchemeAsync(OidcProviderCatalog.Scheme("company")));
        Assert.Equal("second", options.Get(OidcProviderCatalog.Scheme("company")).ClientId);
        Assert.Equal(TimeSpan.FromMinutes(5), catalog.Configuration.TicketLifetime);

        builder.Configuration["Security:Oidc:Providers:0:Authority"] = "http://insecure.example.test";
        ((IConfigurationRoot)builder.Configuration).Reload();
        Assert.Equal("https://id.example.test", catalog.Find("company").Match(
            () => throw new InvalidOperationException("The enabled provider should be present."),
            provider => provider.Authority));
        Assert.Equal("second", options.Get(OidcProviderCatalog.Scheme("company")).ClientId);

        builder.Configuration["Frontend:Url"] = "http://behind.example.test/";
        ((IConfigurationRoot)builder.Configuration).Reload();
        Assert.Equal("https://id.example.test", catalog.Find("company").Match(
            () => throw new InvalidOperationException("The enabled provider should be present."),
            provider => provider.Authority));
        Assert.Equal("second", options.Get(OidcProviderCatalog.Scheme("company")).ClientId);

        builder.Configuration["Frontend:Url"] = "https://behind.example.test/";
        builder.Configuration["Security:Oidc:Providers:0:Authority"] = "https://id.example.test";
        builder.Configuration["Security:Oidc:Providers:0:Id"] = "replacement";
        ((IConfigurationRoot)builder.Configuration).Reload();
        Assert.Null(await schemes.GetSchemeAsync(OidcProviderCatalog.Scheme("company")));
        Assert.NotNull(await schemes.GetSchemeAsync(OidcProviderCatalog.Scheme("replacement")));
        Assert.Equal(None, catalog.Find("company"));
        Assert.NotEqual(None, catalog.Find("replacement"));

        builder.Configuration["Security:Oidc:Providers:0:Enabled"] = "false";
        ((IConfigurationRoot)builder.Configuration).Reload();
        Assert.Equal(None, catalog.Find("replacement"));
        Assert.Null(await schemes.GetSchemeAsync(OidcProviderCatalog.Scheme("replacement")));
        Assert.DoesNotContain(await schemes.GetRequestHandlerSchemesAsync(),
            scheme => scheme.Name == OidcProviderCatalog.Scheme("replacement"));
    }

    [Fact]
    public void TicketsAreBrowserBoundAndSingleUse()
    {
        var store = new OidcTicketStore(new(new() { Providers = [Provider] }), new FixedTimeProvider(Now));
        var code = store.Issue(Identity, "flow", "proof");
        Assert.Equal(None, store.Redeem(code, _ => "wrong"));
        Assert.Equal(None, store.Redeem(code, _ => None));
        var ticket = store.Redeem(code, flow => (flow == "flow" ? "proof" : null).ToOption());
        Assert.Equal(Identity, ticket.Match(
            () => throw new InvalidOperationException("The valid ticket should be redeemed."),
            redeemed => redeemed.Identity));
        Assert.Equal(None, store.Redeem(code, _ => "proof"));
    }

    [Fact]
    public void TicketReservationsAreExclusiveAndRollbackRestoresTheTicket()
    {
        var store = new OidcTicketStore(new(new() { Providers = [Provider] }), new FixedTimeProvider(Now));
        var code = store.Issue(Identity, "flow", "proof");
        var reservationOption = store.Reserve(code, _ => "proof");
        Assert.NotEqual(None, reservationOption);
        using (var reservation = reservationOption.Match(
                   () => throw new InvalidOperationException("The first ticket reservation should succeed."),
                   value => value))
        {
            Assert.Equal(None, store.Reserve(code, _ => "proof"));
            Assert.Equal(None, store.Redeem(code, _ => "proof"));
        }
        using var retry = store.Reserve(code, _ => "proof").Match(
            () => throw new InvalidOperationException("The released ticket should be reservable again."),
            value => value);
        retry.Commit();
        Assert.Equal(None, store.Redeem(code, _ => "proof"));
    }

    [Fact]
    public void ExpiredTicketsCannotBeRedeemedAndCapacityIsBounded()
    {
        var clock = new MutableClock(Now);
        var store = new OidcTicketStore(new(new() { MaxPendingTickets = 1, Providers = [Provider] }), clock);
        var code = store.Issue(Identity, "flow", "proof");
        Assert.Throws<InvalidOperationException>(() => store.Issue(Identity, "other", "proof"));
        clock.Now = Now.AddMinutes(2);
        Assert.Equal(None, store.Redeem(code, _ => "proof"));
        Assert.NotEmpty(store.Issue(Identity, "other", "proof"));
    }

    [Fact]
    public async Task ConcurrentRedemptionSucceedsOnlyOnce()
    {
        var store = new OidcTicketStore(new(new() { Providers = [Provider] }), new FixedTimeProvider(Now));
        var code = store.Issue(Identity, "flow", "proof");
        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ =>
            Task.Run(() => store.Redeem(code, _ => "proof"))));
        Assert.Single(results, result => result.Match(() => false, _ => true));
    }

    [Fact]
    public void ClaimsReadRepeatedAndJsonArrayRolesWithoutTrustingOtherClaims()
    {
        var principal = Principal(new("roles", "editor"), new("roles", "[\"reader\",\"editor\"]"),
            new("email", "user@example.test"), new("email_verified", "true"), new(ClaimTypes.Role, "Administrator"));
        var identity = OidcIdentity.FromPrincipal(Provider, principal);
        Assert.Equal(["editor", "reader"], identity.Roles.Order().ToArray());
        Assert.True(identity.EmailVerified);
        Assert.Equal("subject", identity.Subject);
        Assert.Equal("https://id.example.test", identity.Issuer);
    }

    [Fact]
    public void ClaimsSupportNestedProviderRolePaths()
    {
        var identity = OidcIdentity.FromPrincipal(Provider with { RoleClaimType = "realm_access.roles" },
            Principal(new Claim("realm_access", "{\"roles\":[\"editor\",\"reader\"]}")));
        Assert.Equal(["editor", "reader"], identity.Roles);
    }

    [Fact]
    public void ClaimsRejectMissingSubjectAndMalformedRoles()
    {
        Assert.Throws<InvalidOperationException>(() => OidcIdentity.FromPrincipal(Provider, new(new ClaimsIdentity())));
        Assert.Throws<InvalidOperationException>(() =>
            OidcIdentity.FromPrincipal(Provider, Principal(new Claim("roles", "[42]"))));
        Assert.False(OidcIdentity.FromPrincipal(Provider, Principal(new Claim("email", "user@example.test"))).EmailVerified);
    }

    [Fact]
    public void ClaimsRejectMalformedNestedRolePathsAndReadEmptyOrJsonRoles()
    {
        Assert.ThrowsAny<System.Text.Json.JsonException>(() => OidcIdentity.FromPrincipal(
            Provider with { RoleClaimType = "realm_access.roles" },
            Principal(new Claim("realm_access", "{"))));
        Assert.Throws<InvalidOperationException>(() => OidcIdentity.FromPrincipal(
            Provider with { RoleClaimType = "realm_access.roles" },
            Principal(new Claim("realm_access", "{\"other\":[]}"))));
        Assert.Throws<InvalidOperationException>(() => OidcIdentity.FromPrincipal(
            Provider with { RoleClaimType = "realm_access.roles" },
            Principal(new Claim("realm_access", "{\"roles\":\" \"}"))));
        Assert.Throws<InvalidOperationException>(() => OidcIdentity.FromPrincipal(
            Provider with { RoleClaimType = "realm_access.roles" },
            Principal(new Claim("realm_access", "{\"roles\":[\"editor\",42]}"))));

        var identity = OidcIdentity.FromPrincipal(Provider,
            Principal(new("roles", "[]"), new("email", "user@example.test"),
                new("email_verified", "TRUE"), new("name", "Ada")));
        Assert.Empty(identity.Roles);
        Assert.True(identity.EmailVerified);
        Assert.Equal("Ada", identity.DisplayName.Match(() => "", value => value));
        Assert.Equal("user@example.test", identity.Email.Match(() => "", value => value));

        Assert.Empty(OidcIdentity.FromPrincipal(Provider,
            Principal(new("roles", "   "), new("roles", "[]"))).Roles);
    }

    [Fact]
    public void ClaimsRejectMissingIssuerOrSubjectAndValidateRoleClaimShapes()
    {
        Assert.Throws<InvalidOperationException>(() => OidcIdentity.FromPrincipal(
            Provider, new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "subject")]))));
        Assert.Throws<InvalidOperationException>(() => OidcIdentity.FromPrincipal(
            Provider, new ClaimsPrincipal(new ClaimsIdentity([new Claim("iss", "issuer")]))));

        Assert.Equal(["42"], OidcIdentity.FromPrincipal(
            Provider, Principal(new Claim("roles", "42"))).Roles);
        var jsonArray = OidcIdentity.FromPrincipal(Provider,
            Principal(new Claim("roles", "[\"reader\",\"reader\",\"editor\"]")));
        Assert.Equal(["editor", "reader"], jsonArray.Roles.Order().ToArray());
    }

    private static ClaimsPrincipal Principal(params Claim[] claims) => new(new ClaimsIdentity(
        new Claim[] { new("iss", "https://id.example.test"), new("sub", "subject") }.Concat(claims), "oidc"));

    private sealed class MutableClock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
