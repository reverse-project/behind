using Behind.Common;
using Behind.Common.Logging;
using Behind.Core.Common.Configuration;
using Behind.Core.Database;
using Behind.Core.Domain;
using Behind.Core.WebApi.Endpoints;
using Behind.Core.WebApi.Identity;
using Behind.Core.WebApi.MagicLinks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi.TwoFactor;

public interface ITwoFactorSignIn
{
    Task<IResult> Complete(
        Guid userId,
        Option<MagicLinkFunction> function,
        Option<IReadOnlyList<string>> recoveryCodes,
        HttpContext httpContext,
        Option<TwoFactorTicket> ticket = default);
}

public sealed class TwoFactorSignIn(
    UserManager<ApplicationUser> userManager,
    IOptions<SecurityConfiguration> security,
    ISessionCommands sessionCommands,
    IWallOfShameQueries wallOfShameQueries,
    IPasswordResetGrants passwordResetGrants,
    IMagicLinkCommands magicLinkCommands,
    TimeProvider timeProvider,
    ILogger<TwoFactorSignIn> logger) : ITwoFactorSignIn
{
    public async Task<IResult> Complete(
        Guid userId,
        Option<MagicLinkFunction> function,
        Option<IReadOnlyList<string>> recoveryCodes,
        HttpContext httpContext,
        Option<TwoFactorTicket> ticket = default)
    {
        var nonce = ticket.Bind(challenge => challenge.Nonce.ToOption().Where(_ =>
            challenge.UserId == userId
            && challenge.Function.ToOption() == function
            && challenge.Stage is TwoFactorStage.Verify or TwoFactorStage.Setup));
        if (nonce.IsNone() || !await magicLinkCommands.ConsumeForFunction(
                nonce.Match(() => throw new InvalidOperationException(), value => value),
                userId,
                MagicLinkFunction.TwoFactorChallenge,
                timeProvider.GetUtcNow(),
                httpContext.RequestAborted))
        {
            logger.LogWarning("Second-factor challenge rejected for user {UserId}: invalid or already used", () => [userId]);
            return TwoFactorSignInEndpoints.TicketRejected();
        }

        var user = await userManager.FindByIdAsync(userId.ToString());

        if (user is null)
        {
            return Results.Unauthorized();
        }

        return await security.Value.Jwt.Match(
            none: () => SignInEndpoints.NotConfigured(logger, nameof(Complete)),
            jwtSettings => SignInEndpoints.StartSession(
                user,
                jwtSettings,
                security.Value.EmailConfirmation,
                sessionCommands,
                wallOfShameQueries,
                timeProvider.GetUtcNow(),
                httpContext,
                logger,
                None,
                function.Match<MagicLinkFunction?>(() => null, value => value),
                recoveryCodes.Where(codes => codes.Count > 0)
                    .Match<IReadOnlyList<string>?>(() => null, codes => codes),
                passwordResetGrants,
                emailSignIn: ticket.Bind(challenge => challenge.EmailSignIn.ToOption())));
    }
}
