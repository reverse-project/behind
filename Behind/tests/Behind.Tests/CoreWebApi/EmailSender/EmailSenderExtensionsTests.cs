using Behind.Core.Common.Configuration;
using Behind.Core.WebApi.EmailSender;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Behind.Tests.CoreWebApi.EmailSender;

public class EmailSenderExtensionsTests
{
    [Fact]
    public void GetInstance_WithLoggerEmailConfiguration_ReturnsLoggerEmailSender()
    {

        var configuration = new LoggerEmailConfiguration();
        var logger = Substitute.For<ILogger<LoggerEmailSender>>();
        var environment = FakeHostEnvironment.Production;
        var serviceProvider = Substitute.For<IServiceProvider>();
        serviceProvider.GetService(typeof(ILogger<LoggerEmailSender>)).Returns(logger);
        serviceProvider.GetService(typeof(IHostEnvironment)).Returns(environment);


        var sender = configuration.GetInstance(serviceProvider);


        Assert.IsType<LoggerEmailSender>(sender);
        serviceProvider.Received(1).GetService(typeof(ILogger<LoggerEmailSender>));
    }

    [Fact]
    public void GetInstance_WithSmtpEmailConfiguration_ReturnsSmtpEmailSender()
    {

        var smtpConfig = new SmtpEmailConfiguration(
            "smtp.example.com",
            587,
            new Ssl(true),
            Some((Authentication)new BasicAuthentication("user@example.com", "password")),
            None
        );
        var logger = Substitute.For<ILogger<SmtpEmailSender>>();

        var serviceProvider = Substitute.For<IServiceProvider>();
        serviceProvider.GetService(typeof(ILogger<SmtpEmailSender>)).Returns(logger);


        var sender = smtpConfig.GetInstance(serviceProvider);


        Assert.IsType<SmtpEmailSender>(sender);
        serviceProvider.Received(1).GetService(typeof(ILogger<SmtpEmailSender>));
    }

    [Fact]
    public void GetInstance_WithUnsupportedConfiguration_ThrowsNotSupportedException()
    {

        var unsupportedConfig = new TestEmailConfiguration();
        var serviceProvider = Substitute.For<IServiceProvider>();


        var exception = Assert.Throws<NotSupportedException>(() => unsupportedConfig.GetInstance(serviceProvider));
        Assert.Contains("Unsupported email configuration", exception.Message);
    }

    [Fact]
    public void GetInstance_LoggerEmailConfiguration_DoesNotRequireSmtpOptions()
    {

        var configuration = new LoggerEmailConfiguration();
        var logger = Substitute.For<ILogger<LoggerEmailSender>>();
        var environment = FakeHostEnvironment.Production;
        var serviceProvider = Substitute.For<IServiceProvider>();

        serviceProvider
            .GetService(typeof(ILogger<LoggerEmailSender>))
            .Returns(logger);
        serviceProvider.GetService(typeof(IHostEnvironment)).Returns(environment);


        var sender = configuration.GetInstance(serviceProvider);


        Assert.IsType<LoggerEmailSender>(sender);

        serviceProvider.DidNotReceive().GetService(typeof(IOptions<SmtpEmailConfiguration>));
    }

    private sealed record TestEmailConfiguration() : EmailConfiguration("Test");
}
