using System.Data.Common;

namespace Behind.Operator.Snowflake;

public sealed record SnowflakeCredential
{
    private readonly string? _secret;
    private readonly string? _passphrase;

    private SnowflakeCredential(SnowflakeAuthentication authentication, string? secret, string? passphrase = null)
    {
        Authentication = authentication;
        _secret = secret;
        _passphrase = passphrase;
    }

    public SnowflakeAuthentication Authentication { get; }

    public static SnowflakeCredential KeyPair(string pem, string? passphrase = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pem);
        return new(SnowflakeAuthentication.KeyPair, pem, passphrase);
    }

    public static SnowflakeCredential PersonalAccessToken(string token) =>
        WithSecret(SnowflakeAuthentication.PersonalAccessToken, token);

    public static SnowflakeCredential Password(string password) =>
        WithSecret(SnowflakeAuthentication.Password, password);

    public static SnowflakeCredential OAuth(string accessToken) =>
        WithSecret(SnowflakeAuthentication.OAuth, accessToken);

    public static SnowflakeCredential ExternalBrowser() => new(SnowflakeAuthentication.ExternalBrowser, null);

    internal void Apply(DbConnectionStringBuilder builder)
    {
        builder["authenticator"] = Authentication switch
        {
            SnowflakeAuthentication.KeyPair => "snowflake_jwt",
            SnowflakeAuthentication.PersonalAccessToken => "programmatic_access_token",
            SnowflakeAuthentication.Password => "snowflake",
            SnowflakeAuthentication.OAuth => "oauth",
            SnowflakeAuthentication.ExternalBrowser => "externalbrowser",
            _ => throw new InvalidOperationException("Unsupported authentication.")
        };

        if (_secret is not null)
        {
            var key = Authentication switch
            {
                SnowflakeAuthentication.KeyPair => "private_key",
                SnowflakeAuthentication.Password => "password",
                _ => "token"
            };
            builder[key] = _secret;
        }

        if (_passphrase is not null)
        {
            builder["private_key_pwd"] = _passphrase;
        }
    }

    public override string ToString() => $"SnowflakeCredential {{ Authentication = {Authentication}, Secret = [REDACTED] }}";

    private static SnowflakeCredential WithSecret(SnowflakeAuthentication authentication, string secret)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(secret);
        return new(authentication, secret);
    }
}
