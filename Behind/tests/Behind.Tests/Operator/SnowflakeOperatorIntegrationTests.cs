using System.Collections;
using System.Collections.Immutable;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Behind.Common;
using Behind.Common.Database.Modules;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Snowflake;
using Behind.Operator.WebApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class SnowflakeOperatorIntegrationTests
{
    [Fact]
    public async Task ExternalBrowserUsesDriverAuthenticationWithoutResolvingASecret()
    {
        var connection = new FakeConnection(["VALUE"], [[1]]);
        var resolver = new TestSecretResolver(Encoding.UTF8.GetBytes("unused"), authorized: false);
        string? connectionString = null;
        var binding = new SnowflakeOperatorBinding
        {
            Account = "org-account", User = "operator", ReadOnlyRole = "REPORTING_READ",
            Credential = new SnowflakeOperatorCredential { Authentication = SnowflakeAuthentication.ExternalBrowser }
        };
        var integration = new SnowflakeOperatorIntegration(Configuration(), binding, resolver, options =>
        {
            connectionString = options.BuildConnectionString();
            return new SnowflakeQueryConnector(options, () => connection);
        });
        var result = await integration.ExecuteAsync("SELECT VALUE FROM inventory",
            new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty), Context(), CancellationToken.None);
        Assert.True(result.IsValid);
        Assert.Empty(resolver.References);
        var builder = new Snowflake.Data.Client.SnowflakeDbConnectionStringBuilder { ConnectionString = connectionString };
        Assert.Equal("externalbrowser", builder["authenticator"]);
        Assert.False(builder.ContainsKey("token"));
        Assert.False(builder.ContainsKey("password"));
        Assert.False(builder.ContainsKey("private_key"));
        Assert.Throws<ArgumentException>(() => new SnowflakeOperatorIntegration(Configuration(), binding with
        {
            Credential = binding.Credential with { Secret = new SnowflakeOperatorSecretReference { Provider = "operator", Key = "unused" } }
        }, resolver));
    }

    [Fact]
    public async Task Execute_BindsTypedParametersResolvesAuthorizedCredentialAndMapsRows()
    {
        var connection = new FakeConnection(
            ["ITEM_ID", "LABEL", "ACTIVE"],
            [[42L, "safe", true]]);
        var resolver = new TestSecretResolver(Encoding.UTF8.GetBytes("token-value"));
        var integration = Integration(resolver, connection);
        var context = Context();
        var request = Request(context, new OperatorObject(
            ImmutableDictionary<string, OperatorValue>.Empty
                .Add("id", new OperatorNumber(42))
                .Add("label", new OperatorText("' OR 1=1 --"))
                .Add("time", new OperatorTime(new TimeOnly(10, 30)))));

        var result = await integration.ExecuteAsync(
            "SELECT ITEM_ID, LABEL, ACTIVE FROM inventory WHERE item_id = {{id}} AND label = {{label}} AND start_time = {{time}}",
            request.Parameters, request.Context, CancellationToken.None);

        Assert.True(result.IsValid);
        var records = (OperatorList)result.Match(_ => throw new InvalidOperationException(), value => value);
        var record = (OperatorObject)Assert.Single(records.Values);
        Assert.Equal(new OperatorNumber(42), record.Values["ITEM_ID"]);
        Assert.Equal(new OperatorText("safe"), record.Values["LABEL"]);
        Assert.Equal(new OperatorBoolean(true), record.Values["ACTIVE"]);

        var command = Assert.Single(connection.Commands, item =>
            item.CommandText.StartsWith("SELECT ITEM_ID", StringComparison.Ordinal));
        Assert.Equal("SELECT ITEM_ID, LABEL, ACTIVE FROM inventory WHERE item_id = ? AND label = ? AND start_time = ?", command.CommandText);
        Assert.Equal(3, command.Parameters.Count);
        Assert.Equal(DbType.Decimal, ((DbParameter)command.Parameters[0]!).DbType);
        Assert.Equal(42m, ((DbParameter)command.Parameters[0]!).Value);
        Assert.Equal(DbType.String, ((DbParameter)command.Parameters[1]!).DbType);
        Assert.Equal("' OR 1=1 --", ((DbParameter)command.Parameters[1]!).Value);
        Assert.Equal(DbType.Time, ((DbParameter)command.Parameters[2]!).DbType);
        Assert.Equal(new DateTime(1, 1, 1, 10, 30, 0), ((DbParameter)command.Parameters[2]!).Value);
        Assert.Equal(context.IdentityId, resolver.Contexts.Single().IdentityId);
        Assert.Equal(new OperatorSecretReference("vault", "snowflake/reporting"), resolver.References.Single());
    }

    [Theory]
    [InlineData("DELETE FROM inventory")]
    [InlineData("WITH rows AS (SELECT 1) DELETE FROM inventory")]
    [InlineData("SELECT 1; DELETE FROM inventory")]
    public async Task Execute_RejectsStatementsOutsideTheReadOnlyPolicyBeforeOpeningAConnection(string sql)
    {
        var created = false;
        var options = ConnectionOptions();
        var connector = new SnowflakeQueryConnector(options, () =>
        {
            created = true;
            return new FakeConnection(["VALUE"], [[1]]);
        });

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            connector.ExecuteAsync(sql, ImmutableDictionary<string, SnowflakeValue>.Empty, 10));
        Assert.False(created);
    }

    [Fact]
    public async Task Execute_CancellationCancelsTheRunningCommandAndPropagates()
    {
        var connection = new FakeConnection(["VALUE"], [], blockOnRead: true);
        var connector = new SnowflakeQueryConnector(ConnectionOptions(), () => connection);
        using var cancellation = new CancellationTokenSource();
        var task = connector.ExecuteAsync("SELECT VALUE FROM inventory", ImmutableDictionary<string, SnowflakeValue>.Empty, 10, cancellation.Token);

        await connection.ReadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Contains(connection.Commands, command => command.CancelCount > 0);
    }

    [Fact]
    public async Task Execute_RejectsRowsOutsideTheConfiguredBound()
    {
        var connection = new FakeConnection(["VALUE"], [[1], [2]]);
        var configuration = Configuration() with { MaximumRows = 1 };
        var integration = Integration(new TestSecretResolver(Encoding.UTF8.GetBytes("token")), connection, configuration);

        var result = await Execute(integration, Request(Context(), QueryParameters), CancellationToken.None);

        Assert.False(result.IsValid);
        Assert.Contains(result.Match(errors => errors, _ => ImmutableArray<Error>.Empty),
            error => error.Message == "operator.snowflake.result.limit");
    }

    [Fact]
    public async Task Execute_RejectsNullValuesBecauseOperatorHasNoNullValueType()
    {
        var connection = new FakeConnection(["VALUE"], [[DBNull.Value]]);
        var integration = Integration(new TestSecretResolver(Encoding.UTF8.GetBytes("token")), connection);

        var result = await Execute(integration, Request(Context(), QueryParameters), CancellationToken.None);

        Assert.False(result.IsValid);
        Assert.Contains(result.Match(errors => errors, _ => ImmutableArray<Error>.Empty),
            error => error.Message == "operator.snowflake.query.failed");
    }

    [Fact]
    public async Task Execute_CancellationBeforeCredentialResolutionDoesNotRequestSecrets()
    {
        var connection = new FakeConnection(["VALUE"], [[1]]);
        var resolver = new TestSecretResolver(Encoding.UTF8.GetBytes("token"));
        var integration = Integration(resolver, connection);
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Execute(integration, Request(Context(), QueryParameters), cancellation.Token).AsTask());

        Assert.Empty(resolver.References);
        Assert.Empty(connection.Commands);
    }

    [Fact]
    public async Task Execute_UnauthorizedCredentialResolutionFailsBeforeConnecting()
    {
        var connection = new FakeConnection(["VALUE"], [[1]]);
        var resolver = new TestSecretResolver(Encoding.UTF8.GetBytes("secret"), authorized: false);
        var integration = Integration(resolver, connection);

        var result = await Execute(integration, Request(Context(), QueryParameters), CancellationToken.None);

        Assert.False(result.IsValid);
        Assert.Empty(connection.Commands);
        Assert.DoesNotContain("secret", string.Join(" ", result.Match(errors => errors, _ => ImmutableArray<Error>.Empty)));
    }

    [Fact]
    public async Task Execute_EnforcesConfiguredResultByteLimit()
    {
        var connection = new FakeConnection(["VALUE"], [["long-value"]]);
        var configuration = Configuration() with { MaximumResultBytes = 2 };
        var integration = Integration(new TestSecretResolver(Encoding.UTF8.GetBytes("token")), connection, configuration);

        var result = await Execute(integration, Request(Context(), QueryParameters), CancellationToken.None);

        Assert.False(result.IsValid);
        Assert.Contains(result.Match(errors => errors, _ => ImmutableArray<Error>.Empty),
            error => error.Message == "operator.snowflake.query.Result.PolicyOrResult");
    }

    [Fact]
    public async Task StandardOperatorHostRegistersSnowflakeWithoutExternalResolver()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddOperator();
        builder.Services.AddSingleton(Substitute.For<IOperatorContext>());
        builder.Services.AddSingleton(Substitute.For<IModuleFiles>());
        await using var application = builder.Build();
        await using var scope = application.Services.CreateAsyncScope();
        Assert.Contains(scope.ServiceProvider.GetServices<IOperatorNodeExecutor>(),
            executor => executor.Capability.Reference.Key == "operator.query.snowflake");
    }

    private static SnowflakeOperatorIntegration Integration(
        IOperatorSecretStore resolver,
        FakeConnection connection,
        SnowflakeOperatorConfiguration? configuration = null) =>
        new(configuration ?? Configuration(), new SnowflakeOperatorBinding
            {
                Account = "org-account",
                User = "operator",
                ReadOnlyRole = "REPORTING_READ",
                Credential = new SnowflakeOperatorCredential
                {
                    Authentication = SnowflakeAuthentication.PersonalAccessToken,
                    Secret = new SnowflakeOperatorSecretReference
                    {
                        Provider = "vault",
                        Key = "snowflake/reporting"
                    }
                }
            }, resolver, options => new SnowflakeQueryConnector(options, () => connection));

    private static SnowflakeOperatorConfiguration Configuration() => new();

    private static ValueTask<Validation<OperatorValue>> Execute(
        SnowflakeOperatorIntegration integration, OperatorIntegrationRequest request, CancellationToken cancellationToken) =>
        integration.ExecuteAsync("SELECT ITEM_ID, LABEL, ACTIVE FROM inventory WHERE item_id = {{id}} AND label = {{label}}",
            request.Parameters, request.Context, cancellationToken);

    private static SnowflakeConnectionOptions ConnectionOptions() =>
        new("org-account", "operator", null, "REPORTING_READ",
            SnowflakeCredential.PersonalAccessToken("token"), 30, 1_000_000, 64, 10, 100, 1_000);

    private static OperatorIntegrationRequest Request(OperatorRunContext context, OperatorObject parameters) =>
        new("inventory.lookup", parameters, context, "idempotency");

    private static OperatorRunContext Context() =>
        new(Guid.NewGuid(), OperatorTriggerKind.Manual, "correlation", DateTimeOffset.UtcNow);

    private static OperatorObject QueryParameters { get; } =
        new(ImmutableDictionary<string, OperatorValue>.Empty
            .Add("id", new OperatorNumber(1))
            .Add("label", new OperatorText("safe")));

    private sealed class TestSecretResolver(byte[] value, bool authorized = true) : IOperatorSecretStore
    {
        public List<OperatorSecretReference> References { get; } = [];
        public List<OperatorRunContext> Contexts { get; } = [];

        public ValueTask<Option<ReadOnlyMemory<byte>>> ReadAsync(
            OperatorSecretReference reference,
            OperatorRunContext context,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            References.Add(reference);
            Contexts.Add(context);
            return ValueTask.FromResult<Option<ReadOnlyMemory<byte>>>(
                authorized ? Some(new ReadOnlyMemory<byte>(value)) : None);
        }
    }

    internal sealed class FakeConnection(
        string[] columns,
        object?[][] rows,
        bool blockOnRead = false) : DbConnection
    {
        private bool _isOpen;

        public List<FakeCommand> Commands { get; } = [];
        public TaskCompletionSource ReadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        [AllowNull]
        public override string ConnectionString { get; set; } = "";
        public override string Database => "test";
        public override string DataSource => "fake";
        public override string ServerVersion => "1";
        public override ConnectionState State => _isOpen ? ConnectionState.Open : ConnectionState.Closed;

        public override void ChangeDatabase(string databaseName)
        {
        }

        public override void Close() => _isOpen = false;

        public override void Open() => _isOpen = true;

        public override Task OpenAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            _isOpen = true;
            return Task.CompletedTask;
        }

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
            throw new NotSupportedException();

        protected override DbCommand CreateDbCommand()
        {
            var command = new FakeCommand(this);
            Commands.Add(command);
            return command;
        }

        private DbDataReader CreateReader() =>
            new FakeReader(columns, rows, blockOnRead, ReadStarted);

        public sealed class FakeCommand(FakeConnection connection) : DbCommand
        {
            private readonly FakeParameterCollection _parameters = new();
            private DbConnection? _connection = connection;
            private DbTransaction? _transaction;
            public int CancelCount { get; private set; }
            [AllowNull]
            public override string CommandText { get; set; } = "";
            public override int CommandTimeout { get; set; }
            public override CommandType CommandType { get; set; }
            public override bool DesignTimeVisible { get; set; }
            public override UpdateRowSource UpdatedRowSource { get; set; }
            protected override DbConnection? DbConnection { get => _connection; set => _connection = value; }
            protected override DbParameterCollection DbParameterCollection => _parameters;
            protected override DbTransaction? DbTransaction { get => _transaction; set => _transaction = value; }

            public override void Cancel() => CancelCount++;

            public override int ExecuteNonQuery() => 0;

            public override object ExecuteScalar() => Scalar();

            public override Task<object?> ExecuteScalarAsync(CancellationToken cancellationToken) =>
                Task.FromResult<object?>(Scalar());

            public override Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken) =>
                Task.FromResult(0);

            public override void Prepare()
            {
            }

            protected override DbParameter CreateDbParameter() => new FakeParameter();

            protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior) =>
                connection.CreateReader();

            protected override Task<DbDataReader> ExecuteDbDataReaderAsync(
                CommandBehavior behavior,
                CancellationToken cancellationToken) =>
                Task.FromResult(connection.CreateReader());

            private object Scalar() => CommandText switch
            {
                "SELECT CURRENT_ROLE()" => "REPORTING_READ",
                "SELECT CURRENT_SECONDARY_ROLES()" => """{"roles":""}""",
                _ => 0
            };
        }

        private sealed class FakeParameter : DbParameter
        {
            public override DbType DbType { get; set; }
            public override ParameterDirection Direction { get; set; }
            public override bool IsNullable { get; set; }
            [AllowNull]
            public override string ParameterName { get; set; } = "";
            [AllowNull]
            public override string SourceColumn { get; set; } = "";
            public override object? Value { get; set; }
            public override bool SourceColumnNullMapping { get; set; }
            public override int Size { get; set; }
            public override byte Precision { get; set; }
            public override byte Scale { get; set; }
            public override DataRowVersion SourceVersion { get; set; }

            public override void ResetDbType()
            {
            }
        }

        private sealed class FakeParameterCollection : DbParameterCollection
        {
            private readonly List<DbParameter> _items = [];
            public override int Count => _items.Count;
            public override object SyncRoot => ((ICollection)_items).SyncRoot;

            public override int Add(object value)
            {
                _items.Add((DbParameter)value);
                return _items.Count - 1;
            }

            public override void AddRange(Array values)
            {
                foreach (var value in values)
                {
                    Add(value!);
                }
            }

            public override void Clear() => _items.Clear();
            public override bool Contains(object value) => _items.Contains((DbParameter)value);
            public override bool Contains(string value) => _items.Any(item => item.ParameterName == value);
            public override void CopyTo(Array array, int index) => ((ICollection)_items).CopyTo(array, index);
            public override IEnumerator GetEnumerator() => _items.GetEnumerator();
            public override int IndexOf(object value) => _items.IndexOf((DbParameter)value);
            public override int IndexOf(string parameterName) => _items.FindIndex(item => item.ParameterName == parameterName);
            public override void Insert(int index, object value) => _items.Insert(index, (DbParameter)value);
            public override void Remove(object value) => _items.Remove((DbParameter)value);
            public override void RemoveAt(int index) => _items.RemoveAt(index);
            public override void RemoveAt(string parameterName) => _items.RemoveAt(IndexOf(parameterName));
            protected override DbParameter GetParameter(int index) => _items[index];
            protected override DbParameter GetParameter(string parameterName) => _items[IndexOf(parameterName)];
            protected override void SetParameter(int index, DbParameter value) => _items[index] = value;

            protected override void SetParameter(string parameterName, DbParameter value)
            {
                var index = IndexOf(parameterName);
                if (index < 0)
                {
                    _items.Add(value);
                }
                else
                {
                    _items[index] = value;
                }
            }
        }

        private sealed class FakeReader(
            string[] columns,
            object?[][] rows,
            bool blockOnRead,
            TaskCompletionSource readStarted) : DbDataReader
        {
            private int _rowIndex = -1;
            private bool _closed;

            public override int FieldCount => columns.Length;
            public override bool HasRows => rows.Length > 0;
            public override bool IsClosed => _closed;
            public override int RecordsAffected => -1;
            public override int Depth => 0;
            public override object this[int ordinal] => GetValue(ordinal);
            public override object this[string name] => GetValue(GetOrdinal(name));

            public override bool Read()
            {
                _rowIndex++;
                return _rowIndex < rows.Length;
            }

            public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
            {
                readStarted.TrySetResult();
                if (blockOnRead)
                {
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                return Read();
            }

            public override bool NextResult() => false;
            public override void Close() => _closed = true;
            public override bool GetBoolean(int ordinal) => (bool)GetValue(ordinal);
            public override byte GetByte(int ordinal) => (byte)GetValue(ordinal);
            public override long GetBytes(int ordinal, long dataOffset, byte[]? buffer, int bufferOffset, int length) =>
                throw new NotSupportedException();
            public override char GetChar(int ordinal) => (char)GetValue(ordinal);
            public override long GetChars(int ordinal, long dataOffset, char[]? buffer, int bufferOffset, int length) =>
                throw new NotSupportedException();
            public override string GetDataTypeName(int ordinal) => GetFieldType(ordinal).Name;
            public override DateTime GetDateTime(int ordinal) => (DateTime)GetValue(ordinal);
            public override decimal GetDecimal(int ordinal) => Convert.ToDecimal(GetValue(ordinal), CultureInfo.InvariantCulture);
            public override double GetDouble(int ordinal) => Convert.ToDouble(GetValue(ordinal), CultureInfo.InvariantCulture);
            public override Type GetFieldType(int ordinal) => GetValue(ordinal).GetType();
            public override float GetFloat(int ordinal) => Convert.ToSingle(GetValue(ordinal), CultureInfo.InvariantCulture);
            public override Guid GetGuid(int ordinal) => (Guid)GetValue(ordinal);
            public override short GetInt16(int ordinal) => Convert.ToInt16(GetValue(ordinal), CultureInfo.InvariantCulture);
            public override int GetInt32(int ordinal) => Convert.ToInt32(GetValue(ordinal), CultureInfo.InvariantCulture);
            public override long GetInt64(int ordinal) => Convert.ToInt64(GetValue(ordinal), CultureInfo.InvariantCulture);
            public override string GetName(int ordinal) => columns[ordinal];
            public override int GetOrdinal(string name) => Array.IndexOf(columns, name);
            public override string GetString(int ordinal) => (string)GetValue(ordinal);
            public override object GetValue(int ordinal) => rows[_rowIndex][ordinal] ?? DBNull.Value;
            public override int GetValues(object[] values)
            {
                var count = Math.Min(values.Length, FieldCount);
                for (var index = 0; index < count; index++)
                {
                    values[index] = GetValue(index);
                }
                return count;
            }

            public override bool IsDBNull(int ordinal) => GetValue(ordinal) is DBNull;
            public override Task<bool> IsDBNullAsync(int ordinal, CancellationToken cancellationToken) =>
                Task.FromResult(IsDBNull(ordinal));
            public override IEnumerator GetEnumerator() => rows.GetEnumerator();
        }
    }
}
