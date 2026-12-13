using System.ComponentModel.DataAnnotations;
using Behind.Common;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Domain;
using Behind.Core.WebApi.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.Oidc;

public interface IOidcSignInService
{
    Task<Option<ApplicationUser>> Resolve(OidcIdentity identity, OidcProviderConfiguration provider,
        CancellationToken cancellationToken);
}

public sealed class OidcSignInService(
    IOidcAccountStore accounts,
    UserManager<ApplicationUser> users,
    IOptions<AccountsConfiguration> accountConfiguration,
    IAccessSettingsQueries accessSettings,
    TimeProvider timeProvider,
    ILogger<OidcSignInService> logger) : IOidcSignInService
{
    public async Task<Option<ApplicationUser>> Resolve(OidcIdentity identity, OidcProviderConfiguration provider,
        CancellationToken cancellationToken)
    {
        if (!accountConfiguration.Value.SignIn)
        {
            logger.LogWarning("OIDC account resolution rejected: provider or sign-in is disabled");
            return None;
        }

        var userId = await accounts.FindUser(identity.ProviderId, identity.Issuer, identity.Subject, cancellationToken);
        Option<ApplicationUser> user = await userId.Match<Task<Option<ApplicationUser>>>(
            () => ResolveUnlinked(identity, provider, cancellationToken),
            async id =>
            {
                var existing = (await users.FindByIdAsync(id.ToString())).ToOption();
                return existing.Match(
                    () =>
                    {
                        logger.LogWarning("OIDC account resolution rejected: linked user {UserId} is unavailable", id);
                        return None;
                    },
                    Some);
            });

        return await user.Match<Task<Option<ApplicationUser>>>(
            () => Task.FromResult<Option<ApplicationUser>>(None),
            async existing =>
            {
                await SynchronizeRoles(identity, provider, existing, cancellationToken);
                return Some(existing);
            });
    }

    private async Task<Option<ApplicationUser>> ResolveUnlinked(
        OidcIdentity identity,
        OidcProviderConfiguration provider,
        CancellationToken cancellationToken)
    {
        return await identity.Email
            .Map(email => email.Trim().ToLowerInvariant())
            .Match<Task<Option<ApplicationUser>>>(
                () =>
                {
                    logger.LogWarning("OIDC account resolution rejected: a verified email is required for first sign-in");
                    return Task.FromResult<Option<ApplicationUser>>(None);
                },
                async email =>
                {
                    if (!identity.EmailVerified || string.IsNullOrWhiteSpace(email)
                        || !new EmailAddressAttribute().IsValid(email))
                    {
                        logger.LogWarning("OIDC account resolution rejected: a verified email is required for first sign-in");
                        return None;
                    }

                    var existing = (await users.FindByEmailAsync(email)).ToOption();
                    return await existing.Match<Task<Option<ApplicationUser>>>(
                        () => CreateUnlinkedUser(identity, provider, email, cancellationToken),
                        async user =>
                        {
                            if (!provider.LinkByVerifiedEmail || !user.Emails.Any(address =>
                                    address.ConfirmedAt is not null && string.Equals(
                                        address.Value, email, StringComparison.OrdinalIgnoreCase)))
                            {
                                logger.LogWarning("OIDC account resolution rejected: verified-email linking is not permitted");
                                return None;
                            }

                            await accounts.Link(
                                user.Id, identity.ProviderId, identity.Issuer, identity.Subject, cancellationToken);
                            return Some(user);
                        });
                });
    }

    private async Task<Option<ApplicationUser>> CreateUnlinkedUser(
        OidcIdentity identity,
        OidcProviderConfiguration provider,
        string email,
        CancellationToken cancellationToken)
    {
        if (!provider.AutoCreateUsers || !accountConfiguration.Value.SignUp)
        {
            logger.LogWarning("OIDC account resolution rejected: account creation is disabled");
            return None;
        }

        var newUser = new ApplicationUser
        {
            DisplayName = identity.DisplayName.ToDisplayName(),
            Emails = [new Email(email, timeProvider.GetUtcNow())],
            PendingApproval = (await accessSettings.Current(cancellationToken)).ModeratedSignUp
        };
        var linked = await accounts.CreateAndLinkAtomically(
            async () =>
            {
                var created = await users.CreateAsync(newUser);
                if (!created.Succeeded)
                {
                    logger.LogWarning("OIDC account creation failed ({ErrorCodes})",
                        string.Join(", ", created.Errors.Select(error => error.Code)));
                }

                return created.Succeeded;
            },
            newUser.Id, identity.ProviderId, identity.Issuer, identity.Subject, cancellationToken);
        return linked ? Some(newUser) : None;
    }

    private async Task SynchronizeRoles(
        OidcIdentity identity,
        OidcProviderConfiguration provider,
        ApplicationUser user,
        CancellationToken cancellationToken)
    {
        var mappedRoles = new HashSet<string>(StringComparer.Ordinal);
        var autoRoles = new HashSet<string>(StringComparer.Ordinal);
        foreach (var externalRole in identity.Roles)
        {
            if (TryGetRoleMapping(provider.RoleMappings, externalRole, out var mapped))
            {
                mappedRoles.UnionWith(mapped);
            }
            else if (provider.AutoCreateRoles)
            {
                autoRoles.Add((provider.AutoCreateRolePrefix ?? $"oidc:{provider.Id}:") + externalRole);
            }
        }

        await accounts.SynchronizeRoles(user.Id, identity.ProviderId, mappedRoles.ToArray(), autoRoles.ToArray(), cancellationToken);
    }

    private static bool TryGetRoleMapping(
        IReadOnlyDictionary<string, string[]> roleMappings,
        string externalRole,
        out string[] mappedRoles)
    {
        foreach (var mapping in roleMappings)
        {
            if (string.Equals(mapping.Key, externalRole, StringComparison.Ordinal))
            {
                mappedRoles = mapping.Value;
                return true;
            }
        }

        mappedRoles = [];
        return false;
    }
}
