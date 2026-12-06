using System.Collections.Immutable;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Snowflake.Data.Client;

namespace Behind.Operator.Snowflake;

public sealed class SnowflakeQueryConnector
{
    private static readonly Regex ParameterPattern = new(@"\{\{\s*([A-Za-z_][A-Za-z0-9_]{0,63})\s*\}\}", RegexOptions.CultureInvariant);
    private readonly SnowflakeConnectionOptions _options;
    private readonly Func<DbConnection> _createConnection;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private long _cancellationFailureCount;

    public long CancellationFailureCount => Interlocked.Read(ref _cancellationFailureCount);

    public SnowflakeQueryConnector(SnowflakeConnectionOptions options)
        : this(options, () => new SnowflakeDbConnection())
    {
    }

    internal SnowflakeQueryConnector(SnowflakeConnectionOptions options, Func<DbConnection> createConnection)
        : this(options, createConnection, static (delay, cancellationToken) => Task.Delay(delay, cancellationToken))
    {
    }

    internal SnowflakeQueryConnector(
        SnowflakeConnectionOptions options,
        Func<DbConnection> createConnection,
        Func<TimeSpan, CancellationToken, Task> delay)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(createConnection);
        ArgumentNullException.ThrowIfNull(delay);
        _options = options;
        _createConnection = createConnection;
        _delay = delay;
    }

    public Task<SnowflakeQueryResult> ExecuteAsync(string text, IReadOnlyDictionary<string, SnowflakeValue> parameters,
        int maxRows, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        ArgumentNullException.ThrowIfNull(parameters);
        if (maxRows < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(maxRows));
        }

        if (text.Length > _options.MaximumQueryCharacters)
        {
            throw new InvalidOperationException("The query exceeds its configured length limit.");
        }

        var statements = SnowflakeStatementGate.Split(text);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var commands = ImmutableArray.CreateBuilder<BoundStatement>();
        if (parameters.Count > _options.MaximumParameters)
        {
            throw new InvalidOperationException("The query parameter count exceeds its configured limit.");
        }

        foreach (var statement in statements)
        {
            if (commands.Count == 0 && statement.Length > _options.MaximumQueryCharacters)
            {
                throw new InvalidOperationException("The query exceeds its configured length limit.");
            }
            var orderedValues = ImmutableArray.CreateBuilder<SnowflakeValue>();
            var sql = ParameterPattern.Replace(statement, match =>
            {
                var name = match.Groups[1].Value;
                if (!parameters.TryGetValue(name, out var value))
                {
                    throw new InvalidOperationException("A query parameter is not bound.");
                }
                if (value.Value is string text && text.Length > _options.MaximumParameterCharacters)
                {
                    throw new InvalidOperationException("A query parameter exceeds its configured length limit.");
                }

                used.Add(name);
                orderedValues.Add(value);
                return "?";
            });
            commands.Add(new BoundStatement(sql, orderedValues.ToImmutable()));
        }
        if (used.Count != parameters.Count
            || parameters.Keys.Any(name => !used.Contains(name)))
        {
            throw new InvalidOperationException("A query parameter is unused.");
        }

        return ExecuteCoreAsync(commands.ToImmutable(), maxRows, cancellationToken);
    }

    private sealed record BoundStatement(string Sql, ImmutableArray<SnowflakeValue> Values);

    private async Task<SnowflakeQueryResult> ExecuteCoreAsync(ImmutableArray<BoundStatement> statements,
        int maxRows, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        using var stopTimer = new CancellationTokenSource();
        var timer = CancelAfterAsync(deadline, _options.TimeoutSeconds, stopTimer.Token, _delay);
        var stage = SnowflakeQueryStage.Connection;
        int? statementNumber = null;
        try
        {
            await using var connection = _createConnection();
            connection.ConnectionString = _options.BuildConnectionString();
            await connection.OpenAsync(deadline.Token).ConfigureAwait(false);
            stage = SnowflakeQueryStage.SessionPolicy;
            await ConfigureSessionAsync(connection, deadline.Token).ConfigureAwait(false);
            stage = SnowflakeQueryStage.Query;
            for (var index = 0; index < statements.Length - 1; index++)
            {
                statementNumber = index + 1;
                await using var earlier = CreateCommand(connection, statements[index]);
                using var earlierCancellation = RegisterCancellation(earlier, deadline.Token);
                await using var ignored = await earlier.ExecuteReaderAsync(CommandBehavior.SingleResult, deadline.Token).ConfigureAwait(false);
            }
            statementNumber = statements.Length;
            await using var command = CreateCommand(connection, statements[^1]);

            using var registration = RegisterCancellation(command, deadline.Token);
            await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SingleResult, deadline.Token).ConfigureAwait(false);
            stage = SnowflakeQueryStage.Result;
            if (reader.FieldCount < 1 || reader.FieldCount > _options.MaximumColumns)
            {
                throw new InvalidOperationException("Unexpected result shape.");
            }

            var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToImmutableArray();
            if (columns.Any(string.IsNullOrEmpty) || columns.Distinct(StringComparer.Ordinal).Count() != columns.Length)
            {
                throw new InvalidOperationException("Unexpected result shape.");
            }

            var rows = ImmutableArray.CreateBuilder<ImmutableArray<JsonElement>>();
            long bytes = 0;
            while ((long)rows.Count < (long)maxRows + 1 && await reader.ReadAsync(deadline.Token).ConfigureAwait(false))
            {
                deadline.Token.ThrowIfCancellationRequested();
                var row = ImmutableArray.CreateBuilder<JsonElement>(columns.Length);
                for (var ordinal = 0; ordinal < columns.Length; ordinal++)
                {
                    var json = ToJson(reader.GetValue(ordinal));
                    var valueBytes = Encoding.UTF8.GetByteCount(json.GetRawText());
                    if (valueBytes > _options.MaxResultBytes - bytes)
                    {
                        throw new InvalidOperationException("Result byte limit exceeded.");
                    }
                    bytes += valueBytes;

                    row.Add(json);
                }

                rows.Add(row.ToImmutable());
            }

            return new(columns, rows.ToImmutable());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("Snowflake query canceled.", cancellationToken);
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
            throw new TimeoutException("Snowflake query exceeded its deadline.");
        }
        catch (DbException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("Snowflake query canceled.", cancellationToken);
        }
        catch (DbException) when (deadline.IsCancellationRequested)
        {
            throw new TimeoutException("Snowflake query exceeded its deadline.");
        }
        catch (DbException error)
        {
            throw SnowflakeQueryException.FromDriver(stage, error, statementNumber);
        }
        catch (InvalidOperationException)
        {
            throw new SnowflakeQueryException(stage, SnowflakeQueryFailure.PolicyOrResult, statementNumber);
        }
        catch (JsonException)
        {
            throw new SnowflakeQueryException(stage, SnowflakeQueryFailure.ResultConversion, statementNumber);
        }
        catch (NotSupportedException)
        {
            throw new SnowflakeQueryException(stage, SnowflakeQueryFailure.ResultConversion, statementNumber);
        }
        finally
        {
            stopTimer.Cancel();
            await timer.ConfigureAwait(false);
        }
    }

    private DbCommand CreateCommand(DbConnection connection, BoundStatement statement)
    {
        var command = connection.CreateCommand();
        command.CommandTimeout = _options.TimeoutSeconds;
        command.CommandText = statement.Sql;
        for (var index = 0; index < statement.Values.Length; index++)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = (index + 1).ToString(CultureInfo.InvariantCulture);
            parameter.DbType = statement.Values[index].Type;
            parameter.Value = statement.Values[index].Value;
            command.Parameters.Add(parameter);
        }
        return command;
    }

    private static async Task CancelAfterAsync(
        CancellationTokenSource deadline,
        int seconds,
        CancellationToken stop,
        Func<TimeSpan, CancellationToken, Task> delay)
    {
        try
        {
            var remaining = (long)seconds;
            while (remaining > 0)
            {
                var interval = Math.Min(remaining, 86400);
                await delay(TimeSpan.FromSeconds(interval), stop).ConfigureAwait(false);
                remaining -= interval;
            }
            if (!stop.IsCancellationRequested)
            {
                await deadline.CancelAsync().ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
    }

    private async Task ConfigureSessionAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        if (_options.Credential.Authentication != SnowflakeAuthentication.PersonalAccessToken)
        {
            await ExecuteSetupAsync(connection, "USE SECONDARY ROLES NONE", cancellationToken).ConfigureAwait(false);
        }
        var timeout = _options.TimeoutSeconds.ToString(CultureInfo.InvariantCulture);
        await ExecuteSetupAsync(connection,
            $"ALTER SESSION SET MULTI_STATEMENT_COUNT = 1, STATEMENT_TIMEOUT_IN_SECONDS = {timeout}, STATEMENT_QUEUED_TIMEOUT_IN_SECONDS = {timeout}",
            cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT CURRENT_ROLE()";
        command.CommandTimeout = _options.TimeoutSeconds;
        using var registration = RegisterCancellation(command, cancellationToken);
        var role = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (role is not string actual || !string.Equals(actual, _options.ReadOnlyRole, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The configured role is not active.");
        }
        command.CommandText = "SELECT CURRENT_SECONDARY_ROLES()";
        var secondaryRoles = await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
        if (secondaryRoles is not string json)
        {
            throw new InvalidOperationException("Secondary roles could not be verified.");
        }
        using var state = JsonDocument.Parse(json);
        if (state.RootElement.ValueKind != JsonValueKind.Object ||
            !state.RootElement.TryGetProperty("roles", out var roles) ||
            roles.ValueKind != JsonValueKind.String || roles.GetString() != "")
        {
            throw new InvalidOperationException("Secondary roles must not be active.");
        }
    }

    private async Task ExecuteSetupAsync(DbConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandTimeout = _options.TimeoutSeconds;
        command.CommandText = sql;
        using var registration = RegisterCancellation(command, cancellationToken);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private CommandCancellation RegisterCancellation(DbCommand command, CancellationToken cancellationToken) =>
        new(cancellationToken, () =>
        {
            try
            {
                command.Cancel();
            }
            catch (Exception)
            {
                Interlocked.Increment(ref _cancellationFailureCount);
            }
        });

    private sealed class CommandCancellation : IDisposable
    {
        private readonly CancellationToken _token;
        private readonly Action _cancel;
        private readonly CancellationTokenRegistration _registration;
        private int _canceled;

        public CommandCancellation(CancellationToken token, Action cancel)
        {
            _token = token;
            _cancel = cancel;
            _registration = token.Register(Cancel);
        }

        public void Dispose()
        {
            _registration.Dispose();
            if (_token.IsCancellationRequested)
            {
                Cancel();
            }
        }

        private void Cancel()
        {
            if (Interlocked.Exchange(ref _canceled, 1) == 0)
            {
                _cancel();
            }
        }
    }

    private static JsonElement ToJson(object value) => value switch
    {
        DBNull => JsonSerializer.SerializeToElement<object?>(null),
        string or bool or byte or short or int or long or sbyte or ushort or uint or ulong or
            decimal or float or double or DateTime or DateTimeOffset or TimeSpan or byte[] =>
            JsonSerializer.SerializeToElement(value, value.GetType()),
        _ => throw new InvalidOperationException("Unsupported result type.")
    };
}

internal static class SnowflakeStatementGate
{
    private static readonly HashSet<string> AllowedFirstKeywords = new(StringComparer.OrdinalIgnoreCase)
        { "SELECT", "WITH", "SHOW", "DESCRIBE", "DESC", "LIST" };

    public static ImmutableArray<string> Split(string text)
    {
        var statements = ImmutableArray.CreateBuilder<string>();
        var start = 0;
        var index = 0;
        while (index < text.Length)
        {
            var character = text[index];
            if (character == '-' && HasNext(text, index, '-') ||
                character == '/' && (HasNext(text, index, '*') || HasNext(text, index, '/')))
            {
                SkipComment(text, ref index);
            }
            else if (character is '\'' or '"')
            {
                SkipQuoted(text, ref index, character);
            }
            else if (character == '$' && HasNext(text, index, '$'))
            {
                SkipDollarQuote(text, ref index);
            }
            else if (character == ';')
            {
                var statement = text[start..index].Trim();
                Validate(statement);
                statements.Add(statement);
                index++;
                start = index;
            }
            else
            {
                index++;
            }
        }

        if (HasStatementContent(text, start))
        {
            var statement = text[start..].Trim();
            Validate(statement);
            statements.Add(statement);
        }
        if (statements.Count == 0)
        {
            throw new InvalidOperationException("At least one SQL statement is required.");
        }
        return statements.ToImmutable();
    }

    public static void Validate(string text)
    {
        var index = 0;
        var firstKeyword = ReadFirstKeyword(text, ref index);
        if (firstKeyword is null)
        {
            throw new InvalidOperationException("A SQL statement is required.");
        }
        if (!AllowedFirstKeywords.Contains(firstKeyword))
        {
            throw new InvalidOperationException("Only read-only statements are allowed.");
        }

        var semicolonSeen = false;
        var depth = 0;
        var awaitingCteBody = false;
        var cteBodyClosed = false;
        while (index < text.Length)
        {
            var character = text[index];
            if (char.IsWhiteSpace(character))
            {
                index++;
                continue;
            }

            if (character == '-' && HasNext(text, index, '-') ||
                character == '/' && (HasNext(text, index, '*') || HasNext(text, index, '/')))
            {
                SkipComment(text, ref index);
                continue;
            }

            if (character == '\'' || character == '"')
            {
                SkipQuoted(text, ref index, character);
                continue;
            }

            if (character == '$' && HasNext(text, index, '$'))
            {
                SkipDollarQuote(text, ref index);
                continue;
            }

            if (character == ';')
            {
                if (semicolonSeen)
                {
                    throw new InvalidOperationException("Only one statement is allowed.");
                }

                semicolonSeen = true;
                index++;
                if (HasStatementContent(text, index))
                {
                    throw new InvalidOperationException("Only one statement is allowed.");
                }

                return;
            }

            if (semicolonSeen)
            {
                throw new InvalidOperationException("Only one statement is allowed.");
            }

            if (character == '(')
            {
                if (depth == 0 && awaitingCteBody)
                {
                    depth++;
                    awaitingCteBody = false;
                }
                else
                {
                    depth++;
                }

                index++;
                continue;
            }

            if (character == ')')
            {
                if (depth > 0)
                {
                    depth--;
                    if (depth == 0 && !awaitingCteBody && firstKeyword.Equals("WITH", StringComparison.OrdinalIgnoreCase))
                    {
                        cteBodyClosed = true;
                    }
                }

                index++;
                continue;
            }

            if (depth == 0 && firstKeyword.Equals("WITH", StringComparison.OrdinalIgnoreCase) &&
                (char.IsAsciiLetter(character) || character == '_'))
            {
                var start = index;
                while (index < text.Length && (char.IsAsciiLetterOrDigit(text[index]) || text[index] == '_'))
                {
                    index++;
                }

                var keyword = text[start..index];
                if (cteBodyClosed && IsStatementKeyword(keyword))
                {
                    if (!keyword.Equals("SELECT", StringComparison.OrdinalIgnoreCase))
                    {
                        throw new InvalidOperationException("Only read-only statements are allowed.");
                    }

                    cteBodyClosed = false;
                }

                if (keyword.Equals("AS", StringComparison.OrdinalIgnoreCase))
                {
                    awaitingCteBody = true;
                }

                continue;
            }

            if (depth == 0 && character == ',' && cteBodyClosed)
            {
                cteBodyClosed = false;
            }

            index++;
        }
    }

    private static bool IsStatementKeyword(string keyword) => keyword.ToUpperInvariant() is
        "SELECT" or "INSERT" or "UPDATE" or "DELETE" or "MERGE" or "CREATE" or "ALTER" or "DROP" or
        "TRUNCATE" or "CALL" or "GRANT" or "REVOKE" or "COPY" or "PUT" or "REMOVE";

    private static string? ReadFirstKeyword(string text, ref int index)
    {
        while (index < text.Length)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                index++;
            }
            else if (text[index] == '-' && HasNext(text, index, '-') ||
                text[index] == '/' && (HasNext(text, index, '*') || HasNext(text, index, '/')))
            {
                SkipComment(text, ref index);
            }
            else
            {
                break;
            }
        }

        var start = index;
        while (index < text.Length && (char.IsAsciiLetter(text[index]) || text[index] == '_'))
        {
            index++;
        }

        return start == index ? null : text[start..index];
    }

    private static void SkipComment(string text, ref int index)
    {
        if (text[index] == '-' || HasNext(text, index, '/'))
        {
            index += 2;
            while (index < text.Length && text[index] is not '\r' and not '\n')
            {
                index++;
            }

            return;
        }

        index += 2;
        var depth = 1;
        while (index + 1 < text.Length && depth > 0)
        {
            if (text[index] == '/' && HasNext(text, index, '*'))
            {
                depth++;
                index += 2;
            }
            else if (text[index] == '*' && HasNext(text, index, '/'))
            {
                depth--;
                index += 2;
            }
            else
            {
                index++;
            }
        }
        if (depth != 0)
        {
            throw new InvalidOperationException("Unterminated comment.");
        }
    }

    private static void SkipQuoted(string text, ref int index, char quote)
    {
        index++;
        while (index < text.Length)
        {
            if (quote == '\'' && text[index] == '\\' && index + 1 < text.Length)
            {
                index += 2;
                continue;
            }
            if (text[index] == quote)
            {
                if (HasNext(text, index, quote))
                {
                    index += 2;
                    continue;
                }

                index++;
                return;
            }

            index++;
        }
        throw new InvalidOperationException("Unterminated quoted value.");
    }

    private static void SkipDollarQuote(string text, ref int index)
    {
        index += 2;
        var end = text.IndexOf("$$", index, StringComparison.Ordinal);
        if (end < 0)
        {
            throw new InvalidOperationException("Unterminated quoted value.");
        }
        index = end + 2;
    }

    private static bool HasStatementContent(string text, int index)
    {
        while (index < text.Length)
        {
            if (char.IsWhiteSpace(text[index]))
            {
                index++;
            }
            else if (text[index] == '-' && HasNext(text, index, '-') ||
                text[index] == '/' && (HasNext(text, index, '*') || HasNext(text, index, '/')))
            {
                SkipComment(text, ref index);
            }
            else
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasNext(string text, int index, char expected) => index + 1 < text.Length && text[index + 1] == expected;
}

public sealed class SnowflakeQueryException : Exception
{
    public SnowflakeQueryException(SnowflakeQueryStage stage, SnowflakeQueryFailure failure,
        int? statementNumber = null, int? driverErrorCode = null, string? sqlState = null)
        : base($"Snowflake query failed at {stage}: {failure}. Inspect server-side diagnostics using a privileged operator account.")
    {
        Stage = stage;
        Failure = failure;
        if (statementNumber is < 1)
        {
            throw new ArgumentOutOfRangeException(nameof(statementNumber));
        }
        StatementNumber = statementNumber;
        DriverErrorCode = driverErrorCode;
        SqlState = sqlState is { Length: 5 } && sqlState.All(character =>
            character is >= 'A' and <= 'Z' or >= '0' and <= '9') ? sqlState : null;
    }

    public SnowflakeQueryStage Stage { get; }
    public SnowflakeQueryFailure Failure { get; }
    public int? StatementNumber { get; }
    public int? DriverErrorCode { get; }
    public string? SqlState { get; }

    internal static SnowflakeQueryException FromDriver(SnowflakeQueryStage stage, DbException error, int? statementNumber = null)
    {
        int? driverErrorCode = error is SnowflakeDbException snowflake ? snowflake.ErrorCode : null;
        var sqlState = error is SnowflakeDbException native ? native.SqlState : error.SqlState;
        var failure = SnowflakeQueryFailure.Driver;
        for (Exception? cause = error; cause is not null; cause = cause.InnerException)
        {
            if (!ReferenceEquals(cause, error) && cause is SnowflakeDbException nested)
            {
                driverErrorCode = nested.ErrorCode;
                if (!string.IsNullOrEmpty(nested.SqlState))
                {
                    sqlState = nested.SqlState;
                }
            }
            var classified = cause switch
            {
                AuthenticationException => SnowflakeQueryFailure.Tls,
                SocketException socket => socket.SocketErrorCode switch
                {
                    SocketError.HostNotFound or SocketError.TryAgain or SocketError.NoData => SnowflakeQueryFailure.NameResolution,
                    SocketError.TimedOut => SnowflakeQueryFailure.Timeout,
                    _ => SnowflakeQueryFailure.Network
                },
                HttpRequestException http => http.HttpRequestError switch
                {
                    HttpRequestError.NameResolutionError => SnowflakeQueryFailure.NameResolution,
                    HttpRequestError.SecureConnectionError => SnowflakeQueryFailure.Tls,
                    HttpRequestError.ProxyTunnelError => SnowflakeQueryFailure.Proxy,
                    HttpRequestError.ConnectionError => SnowflakeQueryFailure.Network,
                    _ when http.StatusCode is not null => SnowflakeQueryFailure.Http,
                    _ => SnowflakeQueryFailure.Driver
                },
                TimeoutException or OperationCanceledException => SnowflakeQueryFailure.Timeout,
                _ => SnowflakeQueryFailure.Driver
            };
            if (classified is SnowflakeQueryFailure.NameResolution or SnowflakeQueryFailure.Tls or SnowflakeQueryFailure.Proxy)
            {
                return new(stage, classified, statementNumber, driverErrorCode, sqlState);
            }
            if (classified != SnowflakeQueryFailure.Driver)
            {
                failure = classified;
            }
        }
        return new(stage, failure, statementNumber, driverErrorCode, sqlState);
    }
}

public enum SnowflakeQueryStage
{
    Connection,
    SessionPolicy,
    Query,
    Result
}

public enum SnowflakeQueryFailure
{
    Driver,
    PolicyOrResult,
    ResultConversion,
    NameResolution,
    Network,
    Tls,
    Proxy,
    Http,
    Timeout
}
