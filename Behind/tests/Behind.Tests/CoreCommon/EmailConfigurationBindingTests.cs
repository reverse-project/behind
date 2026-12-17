using Behind.Common.Configuration;
using Behind.Core.Common.Configuration;
using Microsoft.Extensions.Configuration;
using System.ComponentModel;
using System.Globalization;

namespace Behind.Tests.CoreCommon;

public class EmailConfigurationBindingTests
{
    private static Option<EmailConfiguration> Bind(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => $"Email:{pair.Key}", pair => (string?)pair.Value))
            .Build()
            .GetSection(EmailConfiguration.SectionName)
            .GetOptionAware<EmailConfiguration>();

    private static SmtpEmailConfiguration Smtp(params (string Key, string Value)[] extra) =>
        Bind([("Provider", "Smtp"), ("SmtpServer", "smtp.example.com"), ("Port", "587"), ..extra])
            .Match(
                () => throw new InvalidOperationException("The SMTP configuration should be bound."),
                configuration => Assert.IsType<SmtpEmailConfiguration>(configuration));

    private static Authentication AuthenticationOf(SmtpEmailConfiguration smtp) =>
        smtp.Authentication.Match(() => throw new InvalidOperationException("No authentication."), authentication => authentication);

    [Fact]
    public void Bind_SmtpProvider_ReturnsTheSmtpRecord()
    {
        var smtp = Smtp(("Ssl:Enabled", "true"), ("From", "noreply@example.com"));

        Assert.Equal("smtp.example.com", smtp.SmtpServer);
        Assert.Equal(587, smtp.Port);
        Assert.True(smtp.Ssl.Enabled);
        Assert.Equal(Some("noreply@example.com"), smtp.From);
    }

    [Fact]
    public void Bind_LoggerProvider_ReturnsTheLoggerRecord()
    {
        Assert.IsType<LoggerEmailConfiguration>(Bind(("Provider", "Logger")).Match(
            () => throw new InvalidOperationException("The logger configuration should be bound."),
            configuration => configuration));
    }

    [Fact]
    public void Bind_WithoutAProvider_ReturnsNothing()
    {
        Assert.Equal(None, Bind(("SmtpServer", "smtp.example.com")));
    }

    [Fact]
    public void Bind_UnknownProvider_Throws()
    {
        Assert.Throws<NotSupportedException>(() => Bind(("Provider", "Carrier pigeon")));
    }

    [Fact]
    public void Bind_BasicAuthenticationObject_KeepsTheCredentials()
    {
        var basic = Assert.IsType<BasicAuthentication>(AuthenticationOf(Smtp(
            ("Authentication:Type", "Basic"),
            ("Authentication:Username", "user@example.com"),
            ("Authentication:Password", "secret"))));

        Assert.Equal(("user@example.com", "secret"), (basic.Username, basic.Password));
    }

    [Fact]
    public void Bind_NoAuthenticationObject_ReturnsNoAuthentication()
    {
        Assert.IsType<NoAuthentication>(AuthenticationOf(Smtp(("Authentication:Type", "No"))));
    }

    [Fact]
    public void Bind_AuthenticationText_StillWorks()
    {
        Assert.IsType<NoAuthentication>(AuthenticationOf(Smtp(("Authentication", "No"))));
    }

    [Fact]
    public void Bind_AuthenticationWithoutAType_IsNone()
    {
        Assert.Equal(None, Smtp(("Authentication:Username", "user")).Authentication);
    }

    [Fact]
    public void Bind_Templates_KeepsTheNamesAndContents()
    {
        var templates = Smtp(("Templates:ConfirmationEmail", "<b>hi</b>"), ("Templates:MagicLinkEmail", "link"))
            .Templates.Match(() => throw new InvalidOperationException("No templates."), found => found.ToList());

        Assert.Equal(
            [("ConfirmationEmail", "<b>hi</b>"), ("MagicLinkEmail", "link")],
            templates.Select(template => (template.Name, template.Content)));
    }

    [Fact]
    public void Bind_WithoutTemplates_IsNone()
    {
        Assert.Equal(None, Smtp().Templates);
    }

    [Fact]
    public void OptionAwareBinder_HandlesMissingWhitespaceAndScalarOptions()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Number"] = "42",
            ["Blank"] = " ",
            ["Text"] = " ",
            ["Nullable"] = "17"
        }).Build();

        Assert.Equal(Some(Some(42)), configuration.GetSection("Number").GetOptionAware<Option<int>>());
        Assert.Equal(Some((Option<int>)None), configuration.GetSection("Missing").GetOptionAware<Option<int>>());
        Assert.Equal(Some((Option<int>)None), configuration.GetSection("Blank").GetOptionAware<Option<int>>());
        Assert.Equal(Some(" "), configuration.GetSection("Text").GetOptionAware<string>());
        Assert.Equal(Some<int?>(17), configuration.GetSection("Nullable").GetOptionAware<int?>());
    }

    [Fact]
    public void OptionAwareBinder_BindsConstructorDefaultsAndWritableProperties()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Name"] = "configured",
            ["OptionalCount"] = " ",
            ["ReadOnly"] = "ignored"
        }).Build();

        var result = configuration.GetOptionAware<ConstructorSettings>()
            .Match(() => throw new InvalidOperationException(), value => value);

        Assert.Equal("configured", result.Name);
        Assert.Equal(0, result.Count);
        Assert.Null(result.Label);
        Assert.Equal(None, result.OptionalCount);
        Assert.Equal("original", result.ReadOnly);
    }

    [Fact]
    public void OptionAwareBinder_UsesDictionaryConverterAndSkipsNullChildren()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["values:first"] = "one",
            ["values:empty"] = null,
            ["values:nested:child"] = "ignored"
        }).Build();

        var result = configuration.GetSection("values").GetOptionAware<DictionarySettings>()
            .Match(() => throw new InvalidOperationException(), value => value);

        Assert.Equal("one", Assert.Single(result.Values).Value);
    }

    public sealed class ConstructorSettings(string name, int count, string? label)
    {
        public string Name { get; } = name;
        public int Count { get; } = count;
        public string? Label { get; } = label;
        public Option<int> OptionalCount { get; set; }
        public string ReadOnly => "original";
    }

    [TypeConverter(typeof(DictionarySettingsConverter))]
    public sealed record DictionarySettings(IReadOnlyDictionary<string, string?> Values);

    public sealed class DictionarySettingsConverter : TypeConverter
    {
        public override bool CanConvertFrom(ITypeDescriptorContext? context, Type sourceType) =>
            sourceType == typeof(IReadOnlyDictionary<string, string?>) || base.CanConvertFrom(context, sourceType);

        public override object? ConvertFrom(ITypeDescriptorContext? context, CultureInfo? culture, object value) =>
            value is IReadOnlyDictionary<string, string?> dictionary
                ? new DictionarySettings(dictionary)
                : base.ConvertFrom(context, culture, value);
    }
}
