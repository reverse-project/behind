using Behind.Common;
using Behind.Core.Database;
using Behind.Core.Domain;
using Behind.Core.WebApi.TwoFactor;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Behind.Core.WebApi.Endpoints;

public sealed class TwoFactorChallengeFilter(
    AbstractCoreContext database,
    IMagicLinkCommands commands,
    ITwoFactorTickets tickets,
    TimeProvider timeProvider,
    ILogger<TwoFactorChallengeFilter> logger) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var token = context.Arguments.Select(argument => argument switch
        {
            TwoFactorSignInEndpoints.TicketRequest request => request.Ticket.ToOption(),
            TwoFactorSignInEndpoints.CodeRequest request => request.Ticket.ToOption(),
            TwoFactorSignInEndpoints.PasskeyRequest request => request.Ticket.ToOption(),
            TwoFactorSignInEndpoints.PasskeyRegistrationRequest request => request.Ticket.ToOption(),
            EmailTwoFactorEndpoints.VerifyRequest request => request.Ticket.ToOption(),
            _ => default(Option<string>)
        }).FirstOrDefault(value => !value.IsNone());
        var challenge = tickets.Open(token)
            .Where(found => found.Stage is TwoFactorStage.Setup or TwoFactorStage.Verify)
            .Bind(found => found.Nonce.ToOption().Map(nonce => (Ticket: found, Nonce: nonce)));

        return await challenge.Match(
            () => Task.FromResult<object?>(TwoFactorSignInEndpoints.TicketRejected()),
            async valid =>
            {
                var found = valid.Ticket;
                await using var transaction = database.Database.CurrentTransaction is null
                    ? await database.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, context.HttpContext.RequestAborted)
                    : null;
                if (!await commands.LockForFunction(valid.Nonce, found.UserId, MagicLinkFunction.TwoFactorChallenge,
                        timeProvider.GetUtcNow(), context.HttpContext.RequestAborted))
                {
                    logger.LogWarning("Second-factor step rejected for user {UserId}: challenge is no longer usable", found.UserId);
                    return TwoFactorSignInEndpoints.TicketRejected();
                }

                if (found.Stage == TwoFactorStage.Setup
                    && context.HttpContext.Request.Path.StartsWithSegments($"{TwoFactorRoutesExtensions.SignInRoute}/setup")
                    && (await new Behind.Core.Database.Queries.TwoFactorQueries(database)
                        .GetStatus(found.UserId, context.HttpContext.RequestAborted)).IsEnabled)
                {
                    return Results.Conflict(new TwoFactorFailure(TwoFactorFailure.AlreadyEnabled));
                }

                var result = await next(context);
                if (transaction is null)
                {
                    return result;
                }
                if (result is IStatusCodeHttpResult { StatusCode: StatusCodes.Status401Unauthorized })
                {
                    await transaction.RollbackAsync(context.HttpContext.RequestAborted);
                }
                else
                {
                    await transaction.CommitAsync(context.HttpContext.RequestAborted);
                }

                return result;
            });
    }
}
