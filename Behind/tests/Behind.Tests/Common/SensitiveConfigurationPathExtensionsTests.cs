using Behind.Common.Configuration;
using System.Text.Json.Nodes;

namespace Behind.Tests.Common;

public class SensitiveConfigurationPathExtensionsTests
{
    [Theory]
    [InlineData("Security:SecretKey")]
    [InlineData("Security:Jwt:SigningKey")]
    [InlineData("Security:Elevation:DeveloperSecretKey")]
    [InlineData("Security:MagicLink:ActualSecret")]
    [InlineData("Security:MagicLink:OldSecret")]
    [InlineData("Security:DataProtection:CertificatePassword")]
    [InlineData("Email:Authentication:Password")]
    [InlineData("Email:ApiToken")]
    [InlineData("ConnectionStrings:DefaultConnection")]
    [InlineData("ConnectionStrings:Anything:Else")]
    [InlineData("Backend:Caching:ConnectionString")]
    [InlineData("backend:caching:connectionstring")]
    public void IsSensitiveConfigurationPath_MasksSecrets(string path)
    {
        Assert.True(path.IsSensitiveConfigurationPath);
    }

    [Theory]
    [InlineData("Security:Jwt:Issuer")]
    [InlineData("Security:Elevation:Enabled")]
    [InlineData("Security:DataProtection:KeysPath")]
    [InlineData("Database:Key")]
    [InlineData("Backend:DataDirectory")]
    [InlineData("Frontend:Site:Title")]
    public void IsSensitiveConfigurationPath_ShowsPlainSettings(string path)
    {
        Assert.False(path.IsSensitiveConfigurationPath);
    }

    [Fact]
    public void IsSensitiveConfigurationPath_WorksForARootLevelValue()
    {
        Assert.True("Password".IsSensitiveConfigurationPath);
        Assert.False("AllowedHosts".IsSensitiveConfigurationPath);
    }

    [Theory]
    [InlineData("Backend:Notifications:WebPush:PrivateKey", true)]
    [InlineData("backend:notifications:webpush:privatekey", true)]
    [InlineData("Other:PrivateKey", false)]
    [InlineData("Secret:Public", false)]
    [InlineData("MyConnectionStrings:Default", false)]
    [InlineData("Service:ApiKEY", true)]
    [InlineData("", false)]
    public void IsSensitiveConfigurationPath_UsesFinalSegmentAndSpecificPaths(string path, bool expected)
    {
        Assert.Equal(expected, path.IsSensitiveConfigurationPath);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"Caching":{"Provider":"unknown"}}""")]
    [InlineData("""{"Backend":{"Accounts":{"Password":true,"password":false}}}""")]
    [InlineData("""{"Security":{"Accounts":{"SwitchPinMaxLength":null}}}""")]
    public void ConfigurationSchema_RejectsInvalidOrAmbiguousValues(string json)
    {
        var node = JsonNode.Parse(json);

        Assert.False(ConfigurationSchema.IsValid(node));
        Assert.Throws<ConfigurationSchemaException>(() => ConfigurationSchema.Validate(node));
    }
}
