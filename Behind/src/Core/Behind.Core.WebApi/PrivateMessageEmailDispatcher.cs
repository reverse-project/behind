using System.Data;
using System.Net;
using System.Net.Mail;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.WebApi;
using Behind.Core.Database;
using Behind.Core.Database.DataTransferObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Core.WebApi;

public sealed class PrivateMessageEmailDispatcher(
    AbstractCoreContext context, PrivateMessageEmailStore deliveries, PrivateMessageStore messages,
    IModuleEmailSender sender, IConfiguration configuration, ILogger<PrivateMessageEmailDispatcher> logger)
{
    public async Task Deliver(CancellationToken cancellationToken)
    {
        var pending = await deliveries.Pending(cancellationToken);
        if (pending.Count == 0)
        {
            return;
        }
        var frontend = configuration.FrontendUri();
        if (frontend.IsNone())
        {
            logger.LogError("Private message emails remain pending: Frontend:Url must be an absolute HTTP(S) URL without credentials, query or fragment");
            return;
        }
        var frontendUri = frontend.Match(() => throw new InvalidOperationException(), uri => uri);
        foreach (var delivery in pending)
        {
            var claim = await Claim(delivery.Id.Key, cancellationToken);
            if (claim.IsNone())
            {
                continue;
            }
            var claimed = claim.Match(() => throw new InvalidOperationException(), value => value);
            var link = frontendUri.ToFrontendLink($"/private-messages/{claimed.ConversationId}", []);
            try
            {
                await sender.SendEmailAsync(claimed.Email, "New private message",
                    $"<p>You have a new private message.</p><p><a href=\"{WebUtility.HtmlEncode(link)}\">Open private message</a></p>",
                    cancellationToken);
            }
            catch (SmtpException exception) when (exception.StatusCode != SmtpStatusCode.GeneralFailure)
            {
                logger.LogError(exception, "Private message email {DeliveryId} was rejected; attempt {Attempt} of 3",
                    claimed.Id.Key, claimed.Attempts);
                await Save(claimed, "failed", cancellationToken);
                continue;
            }
            await Save(claimed, "sent", cancellationToken);
        }
    }

    private async Task<Option<PrivateMessageEmailDeliveryDto>> Claim(Guid id, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var found = await deliveries.Find(id, cancellationToken);
        if (found.IsNone())
        {
            return None;
        }
        var delivery = found.Match(() => throw new InvalidOperationException(), value => value);
        if (delivery.Status is "sending" or "sent" or "cancelled" || delivery.Attempts >= 3)
        {
            return None;
        }
        if (delivery.Status is not ("pending" or "failed"))
        {
            throw new InvalidOperationException("Invalid private message email delivery state.");
        }
        if (!await context.Users.AnyAsync(user => EF.Property<Guid>(user, "Id") == delivery.UserId, cancellationToken)
            || (await messages.FindEvidence(delivery.UserId, delivery.MessageId, cancellationToken: cancellationToken)).IsNone())
        {
            await Save(delivery, "cancelled", cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return None;
        }
        var claimed = delivery with { Id = new(id, delivery.Id.Version + 1), Status = "sending", Attempts = delivery.Attempts + 1 };
        deliveries.Stage(claimed);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Some(claimed);
    }

    private async Task Save(PrivateMessageEmailDeliveryDto delivery, string status, CancellationToken cancellationToken)
    {
        deliveries.Stage(delivery with { Id = new(delivery.Id.Key, delivery.Id.Version + 1), Status = status });
        await context.SaveChangesAsync(cancellationToken);
    }
}
