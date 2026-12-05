using System.Net;
using System.Net.Mail;
using Behind.Common.Logging;
using Behind.Common.Templating;
using Behind.Core.Common.Configuration;
using Behind.Core.WebApi.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Behind.Core.WebApi.EmailSender;

public abstract class EmailSender : IEmailSender, IEmailSender<ApplicationUser>, IMagicLinkEmailSender
{
    private const string SignInAlertSubject = "New sign-in to your account";

    public virtual Task SendConfirmationLinkAsync(ApplicationUser user, string email, string confirmationLink)
    {
        var template = DefaultEmailTemplates.ConfirmationEmail
            .AddParameter(new Parameter("Email", WebUtility.HtmlEncode(email)))
            .AddParameter(new Parameter("ConfirmationLink", WebUtility.HtmlEncode(confirmationLink)))
            .Render();

        return SendEmailAsync(email, "Confirm your email", template);
    }

    public virtual Task SendPasswordResetCodeAsync(ApplicationUser user, string email, string resetCode)
    {
        var template = DefaultEmailTemplates.PasswordResetCodeEmail
            .AddParameter(new Parameter("Email", WebUtility.HtmlEncode(email)))
            .AddParameter(new Parameter("ResetCode", WebUtility.HtmlEncode(resetCode)))
            .Render();

        return SendEmailAsync(email, "Password reset code", template);
    }

    public virtual Task SendPasswordResetLinkAsync(ApplicationUser user, string email, string resetLink)
    {
        var template = DefaultEmailTemplates.PasswordResetLinkEmail
            .AddParameter(new Parameter("Email", WebUtility.HtmlEncode(email)))
            .AddParameter(new Parameter("ResetLink", WebUtility.HtmlEncode(resetLink)))
            .Render();

        return SendEmailAsync(email, "Password reset link", template);
    }

    public virtual Task SendMagicLinkAsync(ApplicationUser user, string email, string magicLink)
    {
        var template = DefaultEmailTemplates.MagicLinkEmail
            .AddParameter(new Parameter("Email", WebUtility.HtmlEncode(email)))
            .AddParameter(new Parameter("MagicLink", WebUtility.HtmlEncode(magicLink)))
            .Render();

        return SendEmailAsync(email, "Your sign in link", template);
    }

    public Task SendPinProofAsync(ApplicationUser user, string email, string link) =>
        SendEmailAsync(email, "Verify your account-switch PIN request",
            $"<p>To authorize the PIN request you started, <a href=\"{WebUtility.HtmlEncode(link)}\">open your verification link</a> and copy the one-time proof into the original PIN form. If you did not request this, ignore this email.</p>");

    public virtual Task SendLostPasswordLinkAsync(ApplicationUser user, string email, string magicLink) =>
        SendPasswordResetLinkAsync(user, email, magicLink);

    protected virtual SimpleTemplate SignInAlertTemplate => DefaultEmailTemplates.EmailSignInAlert;

    private static string RenderSignInAlert(SimpleTemplate template, EmailSignInContext signIn) =>
        template
            .AddParameter(new Parameter("RemoteIp", WebUtility.HtmlEncode(signIn.RemoteIp)))
            .AddParameter(new Parameter("UserAgent", WebUtility.HtmlEncode(signIn.UserAgent)))
            .Render();

    public virtual Task SendSignInAlertAsync(EmailSignInContext signIn, CancellationToken cancellationToken) =>
        SendDeliveryEmailAsync(signIn.Email, SignInAlertSubject, RenderSignInAlert(SignInAlertTemplate, signIn), cancellationToken);

    internal static Task SendSignInAlertAsync(IEmailSender sender, EmailSignInContext signIn, CancellationToken cancellationToken) =>
        sender is EmailSender configured
            ? configured.SendSignInAlertAsync(signIn, cancellationToken)
            : sender.SendEmailAsync(signIn.Email, SignInAlertSubject, RenderSignInAlert(DefaultEmailTemplates.EmailSignInAlert, signIn));

    public abstract Task SendEmailAsync(string email, string subject, string htmlMessage);

    public virtual Task SendDeliveryEmailAsync(string email, string subject, string htmlMessage, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return SendEmailAsync(email, subject, htmlMessage).WaitAsync(cancellationToken);
    }
}

public sealed class LoggerEmailSender : EmailSender
{
    private readonly ILogger<LoggerEmailSender> _logger;
    private readonly IHostEnvironment _environment;

    public LoggerEmailSender(ILogger<LoggerEmailSender> logger, IHostEnvironment environment)
    {
        _logger = logger;
        _environment = environment;
    }

    public override Task SendEmailAsync(string email, string subject, string htmlMessage)
    {
        _logger.LogInformation("Sending email to {Email} with subject {Subject}", () => [email, subject]);

        if (_environment.IsDevelopment())
        {
            _logger.LogInformation("Email body for {Email}: {Body}", () => [email, htmlMessage]);
        }

        return Task.CompletedTask;
    }

}

public sealed class SmtpEmailSender : EmailSender
{
    private readonly ILogger<SmtpEmailSender> _logger;
    private readonly IOptions<SmtpEmailConfiguration> _emailOptions;

    public SmtpEmailSender(ILogger<SmtpEmailSender> logger, IOptions<SmtpEmailConfiguration> emailOptions)
    {
        _logger = logger;
        _emailOptions = emailOptions;
    }

    protected override SimpleTemplate SignInAlertTemplate =>
        _emailOptions.Value.Templates.Match(
            () => DefaultEmailTemplates.EmailSignInAlert,
            templates => (SimpleTemplate)templates.GetOrDefault(
                DefaultEmailTemplates.EmailSignInAlert.Name, DefaultEmailTemplates.EmailSignInAlert));

    public override Task SendConfirmationLinkAsync(ApplicationUser user, string email, string confirmationLink)
    {
        var template = _emailOptions.Value.Templates.Match(
                none: () => DefaultEmailTemplates.ConfirmationEmail,
                some: t => (SimpleTemplate)t.GetOrDefault("ConfirmationEmail", DefaultEmailTemplates.ConfirmationEmail)
            )
            .AddParameter(new Parameter("Email", WebUtility.HtmlEncode(email)))
            .AddParameter(new Parameter("ConfirmationLink", WebUtility.HtmlEncode(confirmationLink)))
            .Render();

        return SendEmailAsync(email, "Confirm your email", template);
    }

    public override Task SendPasswordResetCodeAsync(ApplicationUser user, string email, string resetCode)
    {
        var template = _emailOptions.Value.Templates.Match(
                none: () => DefaultEmailTemplates.PasswordResetCodeEmail,
                some: t => (SimpleTemplate)t.GetOrDefault("PasswordResetCodeEmail", DefaultEmailTemplates.PasswordResetCodeEmail)
            )
            .AddParameter(new Parameter("Email", WebUtility.HtmlEncode(email)))
            .AddParameter(new Parameter("ResetCode", WebUtility.HtmlEncode(resetCode)))
            .Render();

        return SendEmailAsync(email, "Password reset code", template);
    }

    public override Task SendPasswordResetLinkAsync(ApplicationUser user, string email, string resetLink)
    {
        var template = _emailOptions.Value.Templates.Match(
                none: () => DefaultEmailTemplates.PasswordResetLinkEmail,
                some: t => (SimpleTemplate)t.GetOrDefault("PasswordResetLinkEmail", DefaultEmailTemplates.PasswordResetLinkEmail)
            )
            .AddParameter(new Parameter("Email", WebUtility.HtmlEncode(email)))
            .AddParameter(new Parameter("ResetLink", WebUtility.HtmlEncode(resetLink)))
            .Render();

        return SendEmailAsync(email, "Password reset link", template);
    }

    public override Task SendMagicLinkAsync(ApplicationUser user, string email, string magicLink)
    {
        var template = _emailOptions.Value.Templates.Match(
                none: () => DefaultEmailTemplates.MagicLinkEmail,
                some: t => (SimpleTemplate)t.GetOrDefault("MagicLinkEmail", DefaultEmailTemplates.MagicLinkEmail)
            )
            .AddParameter(new Parameter("Email", WebUtility.HtmlEncode(email)))
            .AddParameter(new Parameter("MagicLink", WebUtility.HtmlEncode(magicLink)))
            .Render();

        return SendEmailAsync(email, "Your sign in link", template);
    }

    public override Task SendEmailAsync(string email, string subject, string htmlMessage) =>
        SendEmailAsync(email, subject, htmlMessage, CancellationToken.None);

    public override Task SendDeliveryEmailAsync(string email, string subject, string htmlMessage, CancellationToken cancellationToken) =>
        SendEmailAsync(email, subject, htmlMessage, cancellationToken);

    public async Task SendEmailAsync(
        string email, string subject, string htmlMessage, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var client = new SmtpClient(_emailOptions.Value.SmtpServer, _emailOptions.Value.Port);

        var authentication = _emailOptions.Value.Authentication.Match(
            none: () => new NoAuthentication(),
            auth => auth
        );

        if (authentication is BasicAuthentication b)
        {
            client.Credentials = new NetworkCredential(b.Username, b.Password);
        }

        client.EnableSsl = _emailOptions.Value.Ssl.Enabled;

        var sender = _emailOptions.Value.SenderAddress.Match(
            () => throw new InvalidOperationException(
                "The SMTP sender address is not configured. Set Email:From or use basic authentication with the mailbox address as the username."),
            address => address);

        using var mailMessage = new MailMessage
        {
            From = new MailAddress(sender),
            Subject = subject,
            Body = htmlMessage,
            IsBodyHtml = true
        };
        mailMessage.To.Add(email);

        mailMessage.Headers.Add("Message-ID", $"<{Guid.NewGuid():N}@{mailMessage.From.Host}>");

        _logger.LogDebug(
            "Sending email from {Sender} to {Email} with subject {Subject} through {SmtpServer}:{Port} (SSL: {SslEnabled})",
            () =>
            [
                sender,
                email,
                subject,
                _emailOptions.Value.SmtpServer,
                _emailOptions.Value.Port,
                _emailOptions.Value.Ssl.Enabled
            ]);

        await client.SendMailAsync(mailMessage, cancellationToken);

        _logger.LogInformation("Email sent successfully to {Email} with subject {Subject}", () => [email, subject]);
    }
}