using Snowflake.Data.Client;

namespace Behind.Operator.Snowflake;

public sealed record SnowflakeConnectionOptions
{
    public SnowflakeConnectionOptions(
        string account,
        string user,
        string? warehouse,
        string readOnlyRole,
        SnowflakeCredential credential,
        int timeoutSeconds,
        long maxResultBytes,
        int maximumColumns,
        int maximumParameters,
        int maximumParameterCharacters,
        int maximumQueryCharacters,
        string? database = null,
        string? schema = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(account);
        ArgumentException.ThrowIfNullOrWhiteSpace(user);
        if (warehouse is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(warehouse);
        }
        ArgumentException.ThrowIfNullOrWhiteSpace(readOnlyRole);
        ArgumentNullException.ThrowIfNull(credential);
        if (account.Length > 255 || !char.IsAsciiLetterOrDigit(account[0]) ||
            !char.IsAsciiLetterOrDigit(account[^1]) ||
            account.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not '-' and not '_' and not '.') ||
            account.Contains("..", StringComparison.Ordinal) ||
            account.EndsWith(".snowflakecomputing.com", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Use an account identifier, not a URL or hostname.", nameof(account));
        }

        if (timeoutSeconds < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(timeoutSeconds));
        }

        if (maxResultBytes < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxResultBytes));
        }

        if (maximumColumns < 1
            || maximumParameters < 0
            || maximumParameterCharacters < 1
            || maximumQueryCharacters < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumColumns));
        }

        Account = account;
        User = user;
        Warehouse = warehouse;
        ReadOnlyRole = readOnlyRole;
        Credential = credential;
        Database = string.IsNullOrWhiteSpace(database) ? null : database;
        Schema = string.IsNullOrWhiteSpace(schema) ? null : schema;
        TimeoutSeconds = timeoutSeconds;
        MaxResultBytes = maxResultBytes;
        MaximumColumns = maximumColumns;
        MaximumParameters = maximumParameters;
        MaximumParameterCharacters = maximumParameterCharacters;
        MaximumQueryCharacters = maximumQueryCharacters;
    }

    internal string Account { get; }
    internal string User { get; }
    internal string? Warehouse { get; }
    internal string ReadOnlyRole { get; }
    internal SnowflakeCredential Credential { get; }
    internal string? Database { get; }
    internal string? Schema { get; }
    internal int TimeoutSeconds { get; }
    internal long MaxResultBytes { get; }
    internal int MaximumColumns { get; }
    internal int MaximumParameters { get; }
    internal int MaximumParameterCharacters { get; }
    internal int MaximumQueryCharacters { get; }

    internal string BuildConnectionString()
    {
        var builder = new SnowflakeDbConnectionStringBuilder
        {
            ["account"] = Account,
            ["user"] = User,
            ["role"] = ReadOnlyRole,
            ["secondary_roles"] = "NONE",
            ["scheme"] = "https",
            ["connection_timeout"] = TimeoutSeconds,
            ["browser_response_timeout"] = TimeoutSeconds,
            ["poolingenabled"] = false,
            ["client_session_keep_alive"] = false,
            ["client_store_temporary_credential"] = false,
            ["client_telemetry_enabled"] = false,
            ["disable_console_login"] = true,
            ["disableretry"] = true,
            ["log_query_text"] = false,
            ["log_query_parameters"] = false,
            ["certrevocationcheckmode"] = "enabled",
            ["enablecrldiskcaching"] = false,
            ["allowcertificateswithoutcrlurl"] = false,
            ["mintls"] = "TLS12"
        };
        if (Warehouse is not null)
        {
            builder["warehouse"] = Warehouse;
        }
        if (Database is not null) { builder["db"] = Database; }
        if (Schema is not null) { builder["schema"] = Schema; }
        Credential.Apply(builder);
        return builder.ConnectionString;
    }

    public override string ToString() => "SnowflakeConnectionOptions { [REDACTED] }";
}
