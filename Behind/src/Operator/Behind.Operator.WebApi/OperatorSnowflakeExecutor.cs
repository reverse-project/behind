using System.Collections.Immutable;
using Behind.Common;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Snowflake;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.DependencyInjection;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.WebApi;

public sealed class OperatorSnowflakeExecutor : IOperatorNodeExecutor
{
    private readonly IServiceProvider services;
    private readonly IOperatorSecretStore secrets;
    private readonly IOptionsMonitor<SnowflakeOperatorConfiguration> configuration;
    private readonly Func<SnowflakeOperatorConfiguration, SnowflakeOperatorBinding, IOperatorSecretStore,
        SnowflakeOperatorIntegration> createIntegration;

    public OperatorSnowflakeExecutor(IServiceProvider services, IOperatorSecretStore secrets,
        IOptionsMonitor<SnowflakeOperatorConfiguration> configuration)
        : this(services, secrets, configuration, static (settings, binding, store) =>
            new SnowflakeOperatorIntegration(settings, binding, store))
    {
    }

    internal OperatorSnowflakeExecutor(IServiceProvider services, IOperatorSecretStore secrets,
        IOptionsMonitor<SnowflakeOperatorConfiguration> configuration,
        Func<SnowflakeOperatorConfiguration, SnowflakeOperatorBinding, IOperatorSecretStore,
            SnowflakeOperatorIntegration> createIntegration)
    {
        this.services = services;
        this.secrets = secrets;
        this.configuration = configuration;
        this.createIntegration = createIntegration;
    }

    public OperatorCapability Capability { get; } = new(
        new OperatorCapabilityReference("operator.query.snowflake", new Version(1, 0, 0)),
        "operator.query.snowflake", OperatorNodeKind.Query, OperatorStage.DataCollection,
        [new OperatorPort("connection", OperatorDataType.Text, true),
         new OperatorPort("sql", OperatorDataType.Text, true),
         new OperatorPort("parameters", OperatorDataType.Object, false)],
        [new OperatorPort("records", OperatorDataType.List, true)],
        ImmutableHashSet.Create(OperatorHost.Web), ["Operator.Write"], false, OperatorRetrySafety.Idempotent);

    public async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        if (!execution.Inputs.TryGetValue("connection", out var connectionValue)
            || connectionValue is not OperatorText connectionText
            || !Guid.TryParse(connectionText.Value, out var id)
            || !execution.Inputs.TryGetValue("sql", out var sqlValue) || sqlValue is not OperatorText sql
            || string.IsNullOrWhiteSpace(sql.Value)
            || execution.Inputs.Keys.Any(key => key is not ("connection" or "sql" or "parameters"))
            || execution.Inputs.TryGetValue("parameters", out var value) && value is not OperatorObject)
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.query.input.invalid"));
        }
        var connection = await services.GetRequiredService<IOperatorContext>().Context.Set<OperatorConnectionRecord>().AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == id && item.Provider == "snowflake", cancellationToken);
        if (connection is null || !Enum.TryParse<SnowflakeAuthentication>(connection.Authentication, out var authentication))
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.query.operation.unavailable"));
        }

        var binding = new SnowflakeOperatorBinding
        {
            Account = connection.Account, User = connection.User,
            Warehouse = connection.Warehouse, Database = connection.Database,
            Schema = connection.Schema, ReadOnlyRole = connection.Role,
            Credential = new SnowflakeOperatorCredential
            {
                Authentication = authentication,
                Secret = connection.SecretId is { } secretId
                    ? new SnowflakeOperatorSecretReference { Provider = "operator", Key = secretId.ToString("D") }
                    : null,
                Passphrase = connection.PassphraseSecretId is { } passphraseId
                    ? Some(new SnowflakeOperatorSecretReference { Provider = "operator", Key = passphraseId.ToString("D") })
                    : None
            }
        };
        SnowflakeOperatorIntegration integration;
        try
        {
            integration = createIntegration(configuration.CurrentValue, binding, secrets);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException)
        {
            return Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.snowflake.query.invalid"));
        }
        var parameters = execution.Inputs.TryGetValue("parameters", out var supplied)
            ? (OperatorObject)supplied
            : new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty);
        var result = await integration.ExecuteAsync(sql.Value, parameters, execution.Context, cancellationToken);
        return result.Map(records => ImmutableDictionary<string, OperatorValue>.Empty.Add("records", records));
    }
}
