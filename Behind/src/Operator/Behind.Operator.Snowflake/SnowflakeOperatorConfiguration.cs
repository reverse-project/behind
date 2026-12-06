using System.Text.Json.Serialization;
using Behind.Common;
using Behind.Operator.Common;

namespace Behind.Operator.Snowflake;

public sealed record SnowflakeOperatorConfiguration
{
    public int TimeoutSeconds { get; init; } = 300;
    public long MaximumResultBytes { get; init; } = 16_777_216;
    public int MaximumRows { get; init; } = 1_000;
    public int MaximumColumns { get; init; } = 64;
    public int MaximumParameters { get; init; } = 256;
    public int MaximumParameterCharacters { get; init; } = 1_000_000;
    public int MaximumQueryCharacters { get; init; } = 1_000_000;

    public void Validate()
    {
        if (TimeoutSeconds < 1
            || MaximumResultBytes < 1
            || MaximumRows < 1
            || MaximumColumns < 1
            || MaximumParameters < 0
            || MaximumParameterCharacters < 1
            || MaximumQueryCharacters < 1)
        {
            throw new ArgumentException("Operator Snowflake configuration is invalid.");
        }
    }
}

public sealed record SnowflakeOperatorBinding
{
    public string Account { get; init; } = "";
    public string User { get; init; } = "";
    public string Warehouse { get; init; } = "";
    public string Database { get; init; } = "";
    public string Schema { get; init; } = "";
    public string ReadOnlyRole { get; init; } = "";
    public SnowflakeOperatorCredential Credential { get; init; } = new();
}

public sealed record SnowflakeOperatorCredential
{
    public SnowflakeAuthentication Authentication { get; init; }
    public SnowflakeOperatorSecretReference? Secret { get; init; }
    public Option<SnowflakeOperatorSecretReference> Passphrase { get; init; }

    internal bool IsValid() =>
        Authentication is SnowflakeAuthentication.KeyPair
            or SnowflakeAuthentication.PersonalAccessToken
            or SnowflakeAuthentication.Password
            or SnowflakeAuthentication.OAuth
            ? Secret is not null && !string.IsNullOrWhiteSpace(Secret.Provider)
                && !string.IsNullOrWhiteSpace(Secret.Key)
                && (Authentication == SnowflakeAuthentication.KeyPair || Passphrase.IsNone())
            : Authentication == SnowflakeAuthentication.ExternalBrowser && Secret is null && Passphrase.IsNone();
}

public sealed record SnowflakeOperatorSecretReference
{
    public string Provider { get; init; } = "";
    public string Key { get; init; } = "";

    internal OperatorSecretReference ToOperatorSecretReference() => new(Provider, Key);
}

[JsonConverter(typeof(JsonStringEnumConverter<SnowflakeAuthentication>))]
public enum SnowflakeAuthentication
{
    KeyPair,
    PersonalAccessToken,
    Password,
    OAuth,
    ExternalBrowser
}
