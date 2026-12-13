using Behind.Common;
using Behind.Core.Database;
using Behind.Core.WebApi.TwoFactor;
using Microsoft.AspNetCore.Http;

namespace Behind.Core.WebApi.Endpoints;

public sealed class EmailTwoFactorAttemptFilter(
    ITwoFactorTickets tickets,
    IMagicLinkCommands commands,
    TimeProvider timeProvider) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.Arguments.OfType<EmailTwoFactorEndpoints.VerifyRequest>().Single();
        var ticket = tickets.Open(request.Ticket.ToOption())
            .Where(found => found.Stage is TwoFactorStage.Verify or TwoFactorStage.Setup);
        return await ticket.Match(
            () => Task.FromResult<object?>(TwoFactorSignInEndpoints.TicketRejected()),
            async found =>
            {
                if (!await EmailTwoFactor.ReserveVerificationAttempt(
                        commands, found.UserId, timeProvider.GetUtcNow(), context.HttpContext.RequestAborted))
                {
                    return Results.Json(new TwoFactorFailure(EmailTwoFactor.RateLimited),
                        statusCode: StatusCodes.Status429TooManyRequests);
                }

                context.HttpContext.Features.Set(new EmailTwoFactorVerificationAttempt(found.UserId));
                return await next(context);
            });
    }
}
