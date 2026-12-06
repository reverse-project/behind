using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Behind.Common;
using Behind.Operator.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Snowflake;

public sealed class SnowflakeOperatorIntegration
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private readonly SnowflakeOperatorConfiguration _configuration;
    private readonly IOperatorSecretStore _secretStore;
    private readonly Func<SnowflakeConnectionOptions, SnowflakeQueryConnector> _createConnector;
    private readonly SnowflakeOperatorBinding _binding;

    public SnowflakeOperatorIntegration(
        SnowflakeOperatorConfiguration configuration,
        SnowflakeOperatorBinding binding,
        IOperatorSecretStore secretStore)
        : this(configuration, binding, secretStore, static options => new SnowflakeQueryConnector(options))
    {
    }

    internal SnowflakeOperatorIntegration(
        SnowflakeOperatorConfiguration configuration,
        SnowflakeOperatorBinding binding,
        IOperatorSecretStore secretStore,
        Func<SnowflakeConnectionOptions, SnowflakeQueryConnector> createConnector)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(binding);
        ArgumentNullException.ThrowIfNull(secretStore);
        ArgumentNullException.ThrowIfNull(createConnector);
        configuration.Validate();
        if (!binding.Credential.IsValid())
        {
            throw new ArgumentException("Snowflake credentials are invalid.", nameof(binding));
        }
        _configuration = configuration;
        _binding = binding;
        _secretStore = secretStore;
        _createConnector = createConnector;
    }

    public async ValueTask<Validation<OperatorValue>> ExecuteAsync(
        string sql, OperatorObject input, OperatorRunContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(sql) || sql.Length > _configuration.MaximumQueryCharacters)
        {
            return Invalid<OperatorValue>(Error("operator.snowflake.query.invalid"));
        }

        try
        {
            var parameters = ReadParameters(input);
            var credential = await ResolveCredentialAsync(_binding.Credential, context, cancellationToken);
            var options = new SnowflakeConnectionOptions(
                _binding.Account,
                _binding.User,
                string.IsNullOrWhiteSpace(_binding.Warehouse) ? null : _binding.Warehouse,
                _binding.ReadOnlyRole,
                credential,
                _configuration.TimeoutSeconds,
                _configuration.MaximumResultBytes,
                _configuration.MaximumColumns,
                _configuration.MaximumParameters,
                _configuration.MaximumParameterCharacters,
                _configuration.MaximumQueryCharacters,
                _binding.Database,
                _binding.Schema);
            var connector = _createConnector(options);
            var result = await connector.ExecuteAsync(
                sql,
                parameters,
                _configuration.MaximumRows,
                cancellationToken);
            if (result.Rows.Length > _configuration.MaximumRows)
            {
                return Invalid<OperatorValue>(Error("operator.snowflake.result.limit"));
            }

            var records = ImmutableArray.CreateBuilder<OperatorValue>(result.Rows.Length);
            foreach (var row in result.Rows)
            {
                if (row.Length != result.Columns.Length)
                {
                    return Invalid<OperatorValue>(Error("operator.snowflake.result.invalid"));
                }

                var values = ImmutableDictionary.CreateBuilder<string, OperatorValue>(StringComparer.Ordinal);
                for (var index = 0; index < result.Columns.Length; index++)
                {
                    values.Add(result.Columns[index], MapResultValue(row[index]));
                }
                records.Add(new OperatorObject(values.ToImmutable()));
            }

            return new OperatorList(records.ToImmutable());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (SnowflakeQueryException error)
        {
            return Invalid<OperatorValue>(Error($"operator.snowflake.query.{error.Stage}.{error.Failure}"));
        }
        catch (TimeoutException)
        {
            return Invalid<OperatorValue>(Error("operator.snowflake.query.timeout"));
        }
        catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
        {
            return Invalid<OperatorValue>(Error("operator.snowflake.query.failed"));
        }
    }

    private async ValueTask<SnowflakeCredential> ResolveCredentialAsync(
        SnowflakeOperatorCredential credential,
        OperatorRunContext context,
        CancellationToken cancellationToken)
    {
        if (credential.Authentication == SnowflakeAuthentication.ExternalBrowser)
        {
            return SnowflakeCredential.ExternalBrowser();
        }
        var secret = await ResolveTextAsync(credential.Secret
            ?? throw new InvalidOperationException("The configured Snowflake credential is unavailable."), context, cancellationToken);
        var passphrase = await credential.Passphrase.Match(
            () => ValueTask.FromResult(""),
            reference => ResolveTextAsync(reference, context, cancellationToken));

        return credential.Authentication switch
        {
            SnowflakeAuthentication.KeyPair => SnowflakeCredential.KeyPair(
                secret,
                string.IsNullOrEmpty(passphrase) ? null : passphrase),
            SnowflakeAuthentication.PersonalAccessToken => SnowflakeCredential.PersonalAccessToken(secret),
            SnowflakeAuthentication.Password => SnowflakeCredential.Password(secret),
            SnowflakeAuthentication.OAuth => SnowflakeCredential.OAuth(secret),
            _ => throw new InvalidOperationException("Unsupported Snowflake credential type.")
        };
    }

    private async ValueTask<string> ResolveTextAsync(
        SnowflakeOperatorSecretReference reference,
        OperatorRunContext context,
        CancellationToken cancellationToken)
    {
        var resolved = await _secretStore.ReadAsync(
            reference.ToOperatorSecretReference(),
            context,
            cancellationToken);
        return resolved.Match(
            () => throw new InvalidOperationException("The configured Snowflake credential is unavailable."),
            value =>
            {
                var bytes = value.ToArray();
                try
                {
                    var text = StrictUtf8.GetString(bytes);
                    if (string.IsNullOrWhiteSpace(text))
                    {
                        throw new InvalidOperationException("The configured Snowflake credential is empty.");
                    }
                    return text;
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(bytes);
                }
            });
    }

    private ImmutableDictionary<string, SnowflakeValue> ReadParameters(OperatorObject parameters)
    {
        if (parameters.Values.Count > _configuration.MaximumParameters)
        {
            throw new InvalidOperationException("The query parameter count exceeds its configured limit.");
        }

        var result = ImmutableDictionary.CreateBuilder<string, SnowflakeValue>(StringComparer.Ordinal);
        foreach (var (name, value) in parameters.Values)
        {
            result.Add(name, value switch
            {
                OperatorText text => SnowflakeValue.Text(text.Value, _configuration.MaximumParameterCharacters),
                OperatorNumber number => SnowflakeValue.Number(number.Value),
                OperatorBoolean boolean => SnowflakeValue.Boolean(boolean.Value),
                OperatorDate date => SnowflakeValue.Date(date.Value),
                OperatorTime time => SnowflakeValue.Time(time.Value),
                OperatorDateTime dateTime => SnowflakeValue.DateTime(dateTime.Value),
                _ => throw new InvalidOperationException("The query parameter type is unsupported.")
            });
        }

        return result.ToImmutable();
    }

    private static OperatorValue MapResultValue(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => new OperatorText(value.GetString() ?? ""),
        JsonValueKind.Number when value.TryGetDecimal(out var number) => new OperatorNumber(number),
        JsonValueKind.True => new OperatorBoolean(true),
        JsonValueKind.False => new OperatorBoolean(false),
        JsonValueKind.Null => throw new InvalidOperationException("Snowflake NULL values cannot be represented by Operator."),
        _ => throw new InvalidOperationException("The Snowflake result value cannot be represented by Operator.")
    };
}
