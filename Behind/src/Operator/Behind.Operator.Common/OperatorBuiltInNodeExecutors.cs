using System.Buffers.Text;
using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Behind.Common;
using Behind.Operator.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Common;

public interface IOperatorSecretStore
{
    ValueTask<Option<ReadOnlyMemory<byte>>> ReadAsync(
        OperatorSecretReference reference,
        OperatorRunContext context,
        CancellationToken cancellationToken);
}

public sealed record OperatorBuiltInNodeConfiguration
{
    public int DefaultRandomTextLength { get; init; } = 16;
    public string DefaultRandomAlphabet { get; init; } = "alphanumeric";
    public string DefaultRandomCharacters { get; init; } = "";
    public int MaximumRandomTextLength { get; init; } = 1024;
    public int MaximumAlphabetCharacters { get; init; } = 256;
    public int DefaultGeneratorCount { get; init; } = 1;
    public int MaximumGeneratorItems { get; init; } = 1000;
    public int MaximumTextCharacters { get; init; } = 1_000_000;
    public int MaximumListItems { get; init; } = 10_000;
    public int MaximumFileEntriesPerPage { get; init; } = 100;
    public int MaximumStructuredDataDepth { get; init; } = 64;
    public long MaximumJsonSchemaEvaluations { get; init; } = 1_000_000;
    public long MaximumXmlSchemaEvaluations { get; init; } = 1_000_000;
    public int XzCompressionPreset { get; init; }
    public int MaximumRegexItems { get; init; } = 10_000;
    public int MaximumRegexPatternCharacters { get; init; } = 2048;
    public int RegexTimeoutMilliseconds { get; init; } = 100;
    public int MaximumTemplateOutputCharacters { get; init; } = 1_000_000;
    public int MaximumTemplateValues { get; init; } = 1_000;
    public int MaximumTemplateExpansions { get; init; } = 1000;
    public string DefaultMergeSeparator { get; init; } = "";
    public string DefaultMergeMode { get; init; } = "list";
    public string DefaultTemplateEscape { get; init; } = "none";
    public string DefaultStringReplacement { get; init; } = "";
    public int MaximumStringRepeatCount { get; init; } = 1000;
    public long DefaultCounterStart { get; init; } = 1;
    public long DefaultCounterStep { get; init; } = 1;
    public int DefaultCounterPad { get; init; }
    public int MaximumCounterPaddingCharacters { get; init; } = 32;
    public string DefaultTimestampFormat { get; init; } = "o";
    public string TimestampUnixFormat { get; init; } = "unix";
    public int MaximumTimestampFormatCharacters { get; init; } = 64;
    public string DefaultHashAlgorithm { get; init; } = "SHA256";
    public string DefaultHashEncoding { get; init; } = "hex";
    public string DefaultDateTimeFormat { get; init; } = "O";
    public int MaximumDateTimeFormatCharacters { get; init; } = 256;
    public int MaximumCalculationExpressionCharacters { get; init; } = 4096;
    public int MaximumCalculationOperations { get; init; } = 4096;
    public int MaximumCalculationNesting { get; init; } = 64;
    public int MaximumCalculationNodes { get; init; } = 500;
    public int MaximumCalculationVariables { get; init; } = 256;

    public void Validate()
    {
        if (DefaultRandomTextLength < 1
            || MaximumRandomTextLength < DefaultRandomTextLength
            || MaximumAlphabetCharacters < 1
            || MaximumAlphabetCharacters > MaximumTextCharacters
            || !IsRandomAlphabet(DefaultRandomAlphabet)
            || DefaultRandomAlphabet == "custom"
                && (string.IsNullOrEmpty(DefaultRandomCharacters)
                    || DefaultRandomCharacters.Length > MaximumAlphabetCharacters)
            || DefaultRandomCharacters.Length > MaximumAlphabetCharacters
            || DefaultGeneratorCount < 1
            || MaximumGeneratorItems < DefaultGeneratorCount
            || MaximumTextCharacters < 1
            || MaximumRandomTextLength > MaximumTextCharacters
            || MaximumGeneratorItems > MaximumListItems
            || MaximumListItems < 1
            || MaximumFileEntriesPerPage < 1
            || MaximumStructuredDataDepth < 1
            || MaximumStructuredDataDepth > MaximumTextCharacters
            || MaximumJsonSchemaEvaluations < 1
            || MaximumXmlSchemaEvaluations < 1
            || XzCompressionPreset is < 0 or > 9
            || MaximumRegexItems < 1
            || MaximumRegexItems > MaximumListItems
            || MaximumRegexPatternCharacters < 1
            || MaximumRegexPatternCharacters > MaximumTextCharacters
            || RegexTimeoutMilliseconds < 1
            || MaximumTemplateOutputCharacters < 1
            || MaximumTemplateOutputCharacters > MaximumTextCharacters
            || MaximumTemplateValues < 1
            || MaximumTemplateValues > MaximumListItems
            || MaximumTemplateExpansions < 1
            || MaximumTemplateExpansions > MaximumListItems
            || DefaultMergeSeparator is null
            || DefaultMergeMode is not ("list" or "concat")
            || DefaultTemplateEscape is not ("none" or "sql-string" or "sql-identifier" or "json")
            || DefaultStringReplacement is null
            || MaximumStringRepeatCount < 0
            || DefaultCounterStep == 0
            || DefaultCounterPad < 0
            || MaximumCounterPaddingCharacters < DefaultCounterPad
            || MaximumCounterPaddingCharacters > MaximumTextCharacters
            || string.IsNullOrEmpty(DefaultTimestampFormat)
            || string.IsNullOrEmpty(TimestampUnixFormat)
            || MaximumTimestampFormatCharacters < 1
            || DefaultTimestampFormat.Length > MaximumTimestampFormatCharacters
            || string.IsNullOrWhiteSpace(DefaultHashAlgorithm)
            || string.IsNullOrWhiteSpace(DefaultDateTimeFormat)
            || MaximumDateTimeFormatCharacters < 1
            || MaximumDateTimeFormatCharacters > MaximumTextCharacters
            || MaximumCalculationExpressionCharacters < 1
            || MaximumCalculationOperations < 1
            || MaximumCalculationNesting < 1
            || MaximumCalculationNodes < 1
            || MaximumCalculationVariables < 1
            || MaximumCalculationVariables > MaximumListItems
            || MaximumCalculationExpressionCharacters > MaximumTextCharacters
            || DefaultMergeSeparator.Length > MaximumTextCharacters
            || DefaultStringReplacement.Length > MaximumTextCharacters
            || DefaultDateTimeFormat.Length > MaximumDateTimeFormatCharacters
            || !HashExecutor.IsSupportedAlgorithm(DefaultHashAlgorithm)
            || DefaultHashEncoding is not ("hex" or "hex-upper" or "base64" or "base64url"))
        {
            throw new ArgumentException("Operator built-in node configuration contains an invalid default or limit.");
        }
    }

    private static bool IsRandomAlphabet(string alphabet) =>
        alphabet is "alphanumeric" or "letters" or "lowercase" or "uppercase" or "digits" or "hex" or "custom";
}

public static class OperatorBuiltInNodeExecutors
{
    public static ImmutableArray<IOperatorNodeExecutor> CreateAll(
        Option<IOperatorSecretStore> secretStore = default,
        Option<OperatorBuiltInNodeConfiguration> configuration = default)
    {
        var settings = configuration.GetOrElse(new OperatorBuiltInNodeConfiguration());
        settings.Validate();
        ImmutableArray<IOperatorNodeExecutor> executors =
        [
            new RandomTextExecutor(settings),
            new CounterExecutor(settings),
            new UuidExecutor(settings),
            new TimestampExecutor(settings),
            new MergeExecutor(settings),
            new TextRecordsExecutor(settings),
            new RegexFilterExecutor(settings),
            new TemplateExecutor(settings),
            new HashExecutor(settings),
            new BinaryHashExecutor(settings),
            new HmacExecutor(secretStore, settings),
            new StringExecutor(settings),
            new ConvertExecutor(settings),
            new DateTimeTransformExecutor(settings),
            new DateAddExecutor(settings),
            new DateFormatExecutor(settings),
            new TimeAddExecutor(settings),
            new TimeFormatExecutor(settings),
            new DateTimeAddExecutor(settings),
            new DateTimeFormatExecutor(settings),
            new CalculateExecutor(settings),
            new OperatorDocumentUtilityExecutor(false, settings),
            new OperatorDocumentUtilityExecutor(true, settings),
            new HtmlParseExecutor(settings),
            new OperatorCompressionUtilityExecutor(false, settings),
            new OperatorCompressionUtilityExecutor(true, settings)
        ];
        return executors.AddRange(executors
            .Where(executor => executor.Capability.Kind == OperatorNodeKind.Transformer)
            .Select(executor => new ExecutionStageNodeExecutor(executor)))
            .AddRange(OperatorTabularNodeExecutors.CreateAll(settings))
            .AddRange(OperatorJsonNodeExecutors.CreateAll(settings))
            .AddRange(OperatorYamlNodeExecutors.CreateAll(settings))
            .AddRange(OperatorXmlNodeExecutors.CreateAll(settings))
            .AddRange(OperatorArchiveNodeExecutors.CreateAll(settings))
            .AddRange(OperatorCollectionNodeExecutors.CreateAll(settings));
    }
}

internal sealed class ExecutionStageNodeExecutor : IOperatorNodeExecutor
{
    private readonly IOperatorNodeExecutor _inner;

    public ExecutionStageNodeExecutor(IOperatorNodeExecutor inner)
    {
        _inner = inner;
        Capability = inner.Capability with
        {
            Reference = inner.Capability.Reference with { Key = $"{inner.Capability.Reference.Key}.execution" },
            Stage = OperatorStage.Execution
        };
    }

    public OperatorCapability Capability { get; }

    public ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution,
        CancellationToken cancellationToken) =>
        _inner.ExecuteAsync(execution, cancellationToken);
}

internal abstract class BuiltInExecutor : IOperatorNodeExecutor
{
    protected BuiltInExecutor(
        string key,
        string nameKey,
        OperatorNodeKind kind,
        OperatorStage stage,
        ImmutableArray<OperatorPort> inputs,
        OperatorDataType output,
        OperatorBuiltInNodeConfiguration configuration,
        OperatorRetrySafety retrySafety = OperatorRetrySafety.Never,
        ImmutableArray<string> requiredPermissions = default,
        bool hasSideEffects = false,
        ImmutableArray<OperatorPort> outputPorts = default)
    {
        Configuration = configuration;
        Capability = new OperatorCapability(
            new OperatorCapabilityReference(key, new Version(1, 0, 0)),
            nameKey,
            kind,
            stage,
            inputs,
            outputPorts.IsDefault ? [new OperatorPort("result", output, true)] : outputPorts,
            ImmutableHashSet.Create(OperatorHost.Web, OperatorHost.Console),
            requiredPermissions.IsDefault ? [] : requiredPermissions,
            hasSideEffects,
            retrySafety);
    }

    public OperatorCapability Capability { get; }
    protected OperatorBuiltInNodeConfiguration Configuration { get; }

    public abstract ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution,
        CancellationToken cancellationToken);

    protected static OperatorPort Input(string name, OperatorDataType type, bool required = true) => new(name, type, required);

    protected static OperatorText Text(OperatorNodeExecution execution, string name) =>
        execution.Inputs.TryGetValue(name, out var value)
            ? value is OperatorText text
                ? text
                : throw Error("operator.input.invalid", $"Input '{name}' must be text.")
            : throw Error("operator.input.missing", $"Input '{name}' is required.");

    protected static OperatorText Text(OperatorNodeExecution execution, string name, string fallback) =>
        execution.Inputs.TryGetValue(name, out var value)
            ? value is OperatorText text
                ? text
                : throw Error("operator.input.invalid", $"Input '{name}' must be text.")
            : new OperatorText(fallback);

    protected static OperatorNumber Number(OperatorNodeExecution execution, string name, decimal fallback) =>
        execution.Inputs.TryGetValue(name, out var value)
            ? value is OperatorNumber number
                ? number
                : throw Error("operator.input.invalid", $"Input '{name}' must be a number.")
            : new OperatorNumber(fallback);

    protected static int GeneratorCount(
        OperatorNodeExecution execution,
        int fallback,
        OperatorBuiltInNodeConfiguration configuration)
    {
        var count = Number(execution, "count", fallback).Value;
        if (count != decimal.Truncate(count) || count < 1 || count > configuration.MaximumGeneratorItems)
        {
            throw Error("operator.generator.count", "Count must be a positive integer within the configured output limit.");
        }

        return (int)count;
    }

    protected static long LongNumber(OperatorNodeExecution execution, string name, long fallback)
    {
        var value = Number(execution, name, fallback).Value;
        if (value != decimal.Truncate(value) || value < long.MinValue || value > long.MaxValue)
        {
            throw Error("operator.generator.counter.value", $"Input '{name}' must be an integer in the 64-bit range.");
        }

        return (long)value;
    }

    protected static int IntegerNumber(OperatorNodeExecution execution, string name, int fallback)
    {
        var value = Number(execution, name, fallback).Value;
        if (value != decimal.Truncate(value) || value < int.MinValue || value > int.MaxValue)
        {
            throw Error("operator.generator.counter.pad", $"Input '{name}' must be a 32-bit integer.");
        }

        return (int)value;
    }

    protected static OperatorValue Value(OperatorNodeExecution execution, string name, OperatorDataType type) =>
        execution.Inputs.TryGetValue(name, out var value) && value.Type == type
            ? value
            : throw Error("operator.input.invalid", $"Input '{name}' must be {type}.");

    protected static string ValueText(OperatorValue value) => value switch
    {
        OperatorText text => text.Value,
        OperatorNumber number => number.Value.ToString(CultureInfo.InvariantCulture),
        OperatorBoolean boolean => boolean.Value ? "true" : "false",
        OperatorDate date => date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        OperatorTime time => time.Value.ToString("O", CultureInfo.InvariantCulture),
        OperatorDateTime dateTime => dateTime.Value.ToString("O", CultureInfo.InvariantCulture),
        OperatorSecretReference => throw Error("operator.input.invalid", "Secret references cannot be converted to text."),
        _ => JsonSerializer.Serialize(ValueJson(value))
    };

    protected static JsonElement ValueJson(OperatorValue value) => value switch
    {
        OperatorText text => JsonSerializer.SerializeToElement(text.Value),
        OperatorNumber number => JsonSerializer.SerializeToElement(number.Value),
        OperatorBoolean boolean => JsonSerializer.SerializeToElement(boolean.Value),
        OperatorDate date => JsonSerializer.SerializeToElement(date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        OperatorTime time => JsonSerializer.SerializeToElement(time.Value.ToString("O", CultureInfo.InvariantCulture)),
        OperatorDateTime dateTime => JsonSerializer.SerializeToElement(dateTime.Value.ToString("O", CultureInfo.InvariantCulture)),
        OperatorTextList texts => JsonSerializer.SerializeToElement(texts.Values),
        OperatorList list => JsonSerializer.SerializeToElement(list.Values.Select(ValueJson).ToArray()),
        OperatorObject obj => JsonSerializer.SerializeToElement(obj.Values.ToDictionary(
            item => item.Key, item => ValueJson(item.Value), StringComparer.Ordinal)),
        OperatorSecretReference => throw Error("operator.input.invalid", "Secret references cannot be serialized."),
        _ => throw Error("operator.input.invalid", "Input value cannot be serialized.")
    };

    protected static Validation<ImmutableDictionary<string, OperatorValue>> Output(OperatorValue value) =>
        Output("result", value);

    protected static Validation<ImmutableDictionary<string, OperatorValue>> Output(string port, OperatorValue value) =>
        Valid(ImmutableDictionary<string, OperatorValue>.Empty.Add(port, value));

    protected static OperatorExecutionException Error(string code, string reason) => new(code, reason);

    protected void CheckTextLength(string value, string label = "text")
    {
        if (value.Length > Configuration.MaximumTextCharacters)
        {
            throw Error("operator.resource.limit", $"The {label} exceeds the configured character limit.");
        }
    }

    protected static void CheckCancellation(CancellationToken cancellationToken) =>
        cancellationToken.ThrowIfCancellationRequested();
}

internal sealed class RandomTextExecutor : BuiltInExecutor
{
    public RandomTextExecutor(OperatorBuiltInNodeConfiguration configuration) : base(
        "operator.generator.random-text", "operator.generator.randomText",
        OperatorNodeKind.Generator, OperatorStage.DataCollection,
        [
            Input("length", OperatorDataType.Number, false),
            Input("alphabet", OperatorDataType.Text, false),
            Input("characters", OperatorDataType.Text, false),
            Input("count", OperatorDataType.Number, false)
        ],
        OperatorDataType.Text,
        configuration,
        outputPorts:
        [
            new OperatorPort("result", OperatorDataType.Text, false),
            new OperatorPort("items", OperatorDataType.TextList, false)
        ])
    {
    }

    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var lengthValue = Number(execution, "length", Configuration.DefaultRandomTextLength).Value;
        if (lengthValue != decimal.Truncate(lengthValue)
            || lengthValue < 1
            || lengthValue > Configuration.MaximumRandomTextLength)
        {
            throw Error("operator.generator.randomText.length", "Length must be a positive integer within the configured range.");
        }

        var count = GeneratorCount(execution, Configuration.DefaultGeneratorCount, Configuration);
        var alphabetName = Text(execution, "alphabet", Configuration.DefaultRandomAlphabet).Value;
        var alphabet = RandomAlphabet(alphabetName, execution, Configuration);
        if (alphabet.Length < 1 || alphabet.Length > Configuration.MaximumAlphabetCharacters)
        {
            throw Error("operator.generator.randomText.alphabet", "Alphabet must contain characters within the configured limit.");
        }

        var results = ImmutableArray.CreateBuilder<string>(count);
        for (var item = 0; item < count; item++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var characters = new char[(int)lengthValue];
            for (var index = 0; index < characters.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                characters[index] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
            }

            results.Add(new string(characters));
        }

        return ValueTask.FromResult(count == 1
            ? Output("result", new OperatorText(results[0]))
            : Output("items", new OperatorTextList(results.ToImmutable())));
    }

    private static string RandomAlphabet(string name, OperatorNodeExecution execution, OperatorBuiltInNodeConfiguration configuration)
    {
        var hasCharacters = execution.Inputs.TryGetValue("characters", out var charactersValue);
        var characters = hasCharacters
            ? charactersValue is OperatorText text
                ? text.Value
                : throw Error("operator.input.invalid", "Input 'characters' must be text.")
            : ConfigurationCharacters(configuration);

        return name switch
        {
            "alphanumeric" when !hasCharacters => "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789",
            "letters" when !hasCharacters => "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ",
            "lowercase" when !hasCharacters => "abcdefghijklmnopqrstuvwxyz",
            "uppercase" when !hasCharacters => "ABCDEFGHIJKLMNOPQRSTUVWXYZ",
            "digits" when !hasCharacters => "0123456789",
            "hex" when !hasCharacters => "0123456789abcdef",
            "custom" when characters.Length > 0 => characters,
            "custom" => throw Error("operator.generator.randomText.characters", "Custom alphabet requires non-empty characters."),
            _ => throw Error("operator.generator.randomText.alphabet", "Characters are allowed only for the custom alphabet.")
        };
    }

    private static string ConfigurationCharacters(OperatorBuiltInNodeConfiguration configuration) =>
        configuration.DefaultRandomCharacters;
}

internal sealed class CounterExecutor : BuiltInExecutor
{
    public CounterExecutor(OperatorBuiltInNodeConfiguration configuration) : base(
        "operator.generator.counter", "operator.generator.counter",
        OperatorNodeKind.Generator, OperatorStage.DataCollection,
        [
            Input("start", OperatorDataType.Number, false),
            Input("step", OperatorDataType.Number, false),
            Input("count", OperatorDataType.Number, false),
            Input("pad", OperatorDataType.Number, false)
        ],
        OperatorDataType.Number,
        configuration,
        OperatorRetrySafety.Idempotent,
        outputPorts:
        [
            new OperatorPort("number", OperatorDataType.Number, false),
            new OperatorPort("text", OperatorDataType.Text, false),
            new OperatorPort("numbers", OperatorDataType.List, false),
            new OperatorPort("texts", OperatorDataType.TextList, false)
        ])
    {
    }

    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var start = LongNumber(execution, "start", Configuration.DefaultCounterStart);
        var step = LongNumber(execution, "step", Configuration.DefaultCounterStep);
        if (step == 0)
        {
            throw Error("operator.generator.counter.step", "Counter step must not be zero.");
        }

        var count = GeneratorCount(execution, Configuration.DefaultGeneratorCount, Configuration);
        var pad = IntegerNumber(execution, "pad", Configuration.DefaultCounterPad);
        if (pad < 0 || pad > Configuration.MaximumCounterPaddingCharacters)
        {
            throw Error("operator.generator.counter.pad", "Padding must be within the configured range.");
        }

        var values = ImmutableArray.CreateBuilder<OperatorValue>(count);
        try
        {
            for (var index = 0; index < count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var value = checked(start + checked(step * index));
                values.Add(pad == 0 ? new OperatorNumber(value) : new OperatorText(Pad(value, pad)));
            }
        }
        catch (OverflowException)
        {
            throw Error("operator.generator.counter.overflow", "Counter exceeded the 64-bit integer range.");
        }

        if (count == 1)
        {
            return ValueTask.FromResult(pad == 0
                ? Output("number", values[0])
                : Output("text", values[0]));
        }

        return ValueTask.FromResult(pad == 0
            ? Output("numbers", new OperatorList(values.ToImmutable()))
            : Output("texts", new OperatorTextList(values.Cast<OperatorText>().Select(item => item.Value).ToImmutableArray())));
    }

    private static string Pad(long value, int width)
    {
        var text = value.ToString(CultureInfo.InvariantCulture);
        return value < 0
            ? "-" + text[1..].PadLeft(width, '0')
            : text.PadLeft(width, '0');
    }
}

internal sealed class UuidExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.generator.uuid", "operator.generator.uuid",
    OperatorNodeKind.Generator, OperatorStage.DataCollection,
    [Input("count", OperatorDataType.Number, false)],
    OperatorDataType.Text, configuration, OperatorRetrySafety.Never,
    outputPorts:
    [
        new OperatorPort("result", OperatorDataType.Text, false),
        new OperatorPort("items", OperatorDataType.TextList, false)
    ])
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var count = GeneratorCount(execution, Configuration.DefaultGeneratorCount, Configuration);
        var values = ImmutableArray.CreateBuilder<string>(count);
        for (var index = 0; index < count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var value = Guid.NewGuid().ToString("D");
            CheckTextLength(value, "UUID output");
            values.Add(value);
        }

        return ValueTask.FromResult(count == 1
            ? Output("result", new OperatorText(values[0]))
            : Output("items", new OperatorTextList(values.ToImmutable())));
    }
}

internal sealed class TimestampExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.generator.timestamp", "operator.generator.timestamp",
    OperatorNodeKind.Generator, OperatorStage.DataCollection,
    [Input("format", OperatorDataType.Text, false)],
    OperatorDataType.DateTime, configuration, OperatorRetrySafety.Idempotent,
    outputPorts:
    [
        new OperatorPort("text", OperatorDataType.Text, true),
        new OperatorPort("unix", OperatorDataType.Number, true),
        new OperatorPort("dateTime", OperatorDataType.DateTime, true),
        new OperatorPort("date", OperatorDataType.Date, true),
        new OperatorPort("time", OperatorDataType.Time, true)
    ])
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var format = Text(execution, "format", Configuration.DefaultTimestampFormat).Value;
        if (format.Length == 0 || format.Length > Configuration.MaximumTimestampFormatCharacters)
        {
            throw Error("operator.generator.timestamp.format", "Timestamp format must be non-empty and within the configured character limit.");
        }

        var now = execution.Context.Clock.ToUniversalTime();
        var unix = now.ToUnixTimeSeconds();
        try
        {
            var formatted = format == Configuration.TimestampUnixFormat
                ? unix.ToString(CultureInfo.InvariantCulture)
                : now.UtcDateTime.ToString(format, CultureInfo.InvariantCulture);
            CheckTextLength(formatted, "timestamp output");
            return ValueTask.FromResult(Valid(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("text", new OperatorText(formatted))
                .Add("unix", new OperatorNumber(unix))
                .Add("dateTime", new OperatorDateTime(now))
                .Add("date", new OperatorDate(DateOnly.FromDateTime(now.UtcDateTime)))
                .Add("time", new OperatorTime(TimeOnly.FromDateTime(now.UtcDateTime)))));
        }
        catch (FormatException exception)
        {
            throw Error("operator.generator.timestamp.format", $"Invalid timestamp format: {exception.Message}");
        }
    }
}

internal sealed class MergeExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.merge", "operator.transform.merge",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [
        Input("value", OperatorDataType.Text, false),
        Input("values", OperatorDataType.TextList, false),
        Input("source", OperatorDataType.List, false),
        Input("mode", OperatorDataType.Text, false),
        Input("separator", OperatorDataType.Text, false),
        Input("distinct", OperatorDataType.Boolean, false)
    ],
    OperatorDataType.Text, configuration, outputPorts:
    [
        new OperatorPort("result", OperatorDataType.Text, false),
        new OperatorPort("items", OperatorDataType.List, false)
    ])
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        var hasValue = execution.Inputs.ContainsKey("value");
        var hasValues = execution.Inputs.ContainsKey("values");
        var hasSource = execution.Inputs.ContainsKey("source");
        if (!hasValue && !hasValues && !hasSource)
        {
            throw Error("operator.input.missing", "Merge requires at least one source.");
        }

        var values = ImmutableArray.CreateBuilder<OperatorValue>();
        if (hasValue)
        {
            values.Add(Value(execution, "value", OperatorDataType.Text));
        }

        if (hasValues)
        {
            var texts = (OperatorTextList)Value(execution, "values", OperatorDataType.TextList);
            values.AddRange(texts.Values.Select(text => new OperatorText(text)));
        }

        if (hasSource)
        {
            values.AddRange(((OperatorList)Value(execution, "source", OperatorDataType.List)).Values);
        }

        if (values.Count > Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "Merge inputs exceed the configured item limit.");
        }

        var mode = Text(execution, "mode", Configuration.DefaultMergeMode).Value;
        if (mode is not ("list" or "concat"))
        {
            throw Error("operator.transform.merge.mode", "Merge mode must be 'list' or 'concat'.");
        }

        var distinct = execution.Inputs.TryGetValue("distinct", out var distinctValue)
            ? distinctValue is OperatorBoolean flag
                ? flag.Value
                : throw Error("operator.input.invalid", "Input 'distinct' must be boolean.")
            : false;
        var selected = ImmutableArray.CreateBuilder<OperatorValue>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!distinct || seen.Add(ValueText(value)))
            {
                selected.Add(value);
            }
        }

        if (mode == "list")
        {
            return ValueTask.FromResult(Output("items", new OperatorList(selected.ToImmutable())));
        }

        var separator = Text(execution, "separator", Configuration.DefaultMergeSeparator).Value;
        CheckTextLength(separator, "separator");
        long length = Math.Max(0, selected.Count - 1) * (long)separator.Length;
        var textValues = ImmutableArray.CreateBuilder<string>(selected.Count);
        foreach (var value in selected)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var text = ValueText(value);
            length += text.Length;
            if (length > Configuration.MaximumTextCharacters)
            {
                throw Error("operator.resource.limit", "Merged text exceeds the output size limit.");
            }

            textValues.Add(text);
        }

        if (length > Configuration.MaximumTextCharacters)
        {
            throw Error("operator.resource.limit", "Merged text exceeds the output size limit.");
        }

        return ValueTask.FromResult(Output(new OperatorText(string.Join(separator, textValues))));
    }
}

internal sealed class TextRecordsExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.text-records", "operator.transform.textRecords",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [
        Input("values", OperatorDataType.TextList),
        Input("field", OperatorDataType.Text, false)
    ],
    OperatorDataType.List, configuration, retrySafety: OperatorRetrySafety.Idempotent)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var values = (OperatorTextList)Value(execution, "values", OperatorDataType.TextList);
        var field = Text(execution, "field", "value").Value;
        if (values.Values.IsDefault || string.IsNullOrWhiteSpace(field) || field.Contains('.'))
        {
            throw Error("operator.transform.text-records.input", "The values and a nonblank field name without dots are required.");
        }

        CheckTextLength(field, "field name");
        if (values.Values.Length > Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "Text records exceed the configured item limit.");
        }

        var records = ImmutableArray.CreateBuilder<OperatorValue>(values.Values.Length);
        long length = 0;
        foreach (var value in values.Values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (value is null)
            {
                throw Error("operator.transform.text-records.input", "Text values cannot be null.");
            }

            length += value.Length;
            if (length > Configuration.MaximumTextCharacters)
            {
                throw Error("operator.resource.limit", "Text records exceed the configured text limit.");
            }

            records.Add(new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add(field, new OperatorText(value))));
        }

        return ValueTask.FromResult(Output(new OperatorList(records.ToImmutable())));
    }
}

internal sealed class RegexFilterExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.regex-filter", "operator.transform.regexFilter",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [
        Input("value", OperatorDataType.Text, false),
        Input("values", OperatorDataType.TextList, false),
        Input("source", OperatorDataType.List, false),
        Input("pattern", OperatorDataType.Text),
        Input("mode", OperatorDataType.Text, false),
        Input("ignoreCase", OperatorDataType.Boolean, false)
    ],
    OperatorDataType.TextList, configuration, outputPorts:
    [
        new OperatorPort("result", OperatorDataType.TextList, false),
        new OperatorPort("text", OperatorDataType.Text, false)
    ])
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        var hasValue = execution.Inputs.ContainsKey("value");
        var hasValues = execution.Inputs.ContainsKey("values");
        var hasSource = execution.Inputs.ContainsKey("source");
        if ((hasValue ? 1 : 0) + (hasValues ? 1 : 0) + (hasSource ? 1 : 0) != 1)
        {
            throw Error("operator.transform.filter.input", "Supply exactly one scalar or list input.");
        }

        var isList = !hasValue;
        var values = hasValue
            ? ImmutableArray.Create(Value(execution, "value", OperatorDataType.Text))
            : hasValues
                ? ((OperatorTextList)Value(execution, "values", OperatorDataType.TextList))
                    .Values.Select(value => (OperatorValue)new OperatorText(value)).ToImmutableArray()
                : ((OperatorList)Value(execution, "source", OperatorDataType.List)).Values;
        var pattern = Text(execution, "pattern").Value;
        if (pattern.Length == 0
            || values.Length > Configuration.MaximumRegexItems
            || values.Length > Configuration.MaximumListItems
            || pattern.Length > Configuration.MaximumRegexPatternCharacters)
        {
            throw Error("operator.resource.limit", "Regex filtering input exceeds its configured limits.");
        }

        var mode = Text(execution, "mode", "include").Value;
        if (mode is not ("include" or "exclude"))
        {
            throw Error("operator.transform.regex.mode", "Filter mode must be 'include' or 'exclude'.");
        }

        var ignoreCase = execution.Inputs.TryGetValue("ignoreCase", out var ignoreCaseValue)
            ? ignoreCaseValue is OperatorBoolean flag
                ? flag.Value
                : throw Error("operator.input.invalid", "Input 'ignoreCase' must be boolean.")
            : false;
        Regex regex;
        try
        {
            regex = new Regex(pattern,
                RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None),
                TimeSpan.FromMilliseconds(Configuration.RegexTimeoutMilliseconds));
        }
        catch (ArgumentException exception)
        {
            throw Error("operator.transform.regex.invalid", $"Invalid regular expression: {exception.Message}");
        }

        var output = ImmutableArray.CreateBuilder<string>();
        long inputLength = pattern.Length;
        var scalarParts = isList
            ? values
            : Regex.Split(ValueText(values[0]), "\\r\\n|\\n")
                .Select(value => (OperatorValue)new OperatorText(value)).ToImmutableArray();
        try
        {
            foreach (var item in scalarParts)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var value = ValueText(item);
                CheckTextLength(value, "regex input");
                inputLength += value.Length;
                if (inputLength > Configuration.MaximumTextCharacters)
                {
                    throw Error("operator.resource.limit", "Regex input exceeds the configured total text limit.");
                }

                var matched = regex.IsMatch(value);
                if (matched == (mode == "include"))
                {
                    output.Add(value);
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            throw Error("operator.transform.regex.timeout", "Regular expression exceeded the configured per-item time limit.");
        }

        return ValueTask.FromResult(isList
            ? Output("result", new OperatorTextList(output.ToImmutable()))
            : Output("text", new OperatorText(string.Join("\n", output))));
    }
}

internal sealed class TemplateExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.template", "operator.transform.template",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [
        Input("template", OperatorDataType.Text),
        Input("values", OperatorDataType.TextList, false),
        Input("parameters", OperatorDataType.Object, false),
        Input("escape", OperatorDataType.Text, false)
    ],
    OperatorDataType.Text, configuration, outputPorts:
    [
        new OperatorPort("result", OperatorDataType.Text, false),
        new OperatorPort("items", OperatorDataType.TextList, false)
    ])
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        var template = Text(execution, "template").Value;
        CheckTextLength(template, "template");
        var values = new SortedDictionary<string, ImmutableArray<string>>(StringComparer.Ordinal);
        var hasList = false;
        long valuesLength = 0;
        if (execution.Inputs.TryGetValue("values", out var valueList))
        {
            if (valueList is not OperatorTextList textList)
            {
                throw Error("operator.input.invalid", "Input 'values' must be a text list.");
            }

            if (textList.Values.Length > Configuration.MaximumTemplateValues)
            {
                throw Error("operator.resource.limit", "Template value count exceeds the configured limit.");
            }

            foreach (var binding in textList.Values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                CheckTextLength(binding, "template value");
                valuesLength += binding.Length;
                var separator = binding.IndexOf('=');
                if (valuesLength > Configuration.MaximumTextCharacters
                    || separator <= 0
                    || !values.TryAdd(binding[..separator], [binding[(separator + 1)..]]))
                {
                    throw Error("operator.transform.template.values", "Template values must be unique 'name=value' text entries.");
                }
            }
        }

        if (execution.Inputs.TryGetValue("parameters", out var parameterValue))
        {
            if (parameterValue is not OperatorObject parameters)
            {
                throw Error("operator.input.invalid", "Input 'parameters' must be an object.");
            }

            if (parameters.Values.Count + values.Count > Configuration.MaximumTemplateValues)
            {
                throw Error("operator.resource.limit", "Template parameter count exceeds the configured limit.");
            }

            foreach (var (name, value) in parameters.Values.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                cancellationToken.ThrowIfCancellationRequested();
                ImmutableArray<string> items = value switch
                {
                    OperatorTextList textItems => textItems.Values,
                    OperatorList listItems => listItems.Values.Select(ValueText).ToImmutableArray(),
                    _ => [ValueText(value)]
                };
                hasList |= value is OperatorTextList or OperatorList;
                foreach (var item in items)
                {
                    CheckTextLength(item, "template parameter");
                    valuesLength += item.Length;
                }

                if (valuesLength > Configuration.MaximumTextCharacters
                    || !values.TryAdd(name, items))
                {
                    throw Error("operator.transform.template.values", "Template parameter names must be unique and within the configured text limit.");
                }
            }
        }

        var escape = Text(execution, "escape", Configuration.DefaultTemplateEscape).Value;
        if (escape is not ("none" or "sql-string" or "sql-identifier" or "json"))
        {
            throw Error("operator.transform.template.escape", "Template escape must be none, sql-string, sql-identifier, or json.");
        }

        var bindings = new List<ImmutableDictionary<string, string>> { ImmutableDictionary<string, string>.Empty };
        foreach (var (name, items) in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var expandedCount = (long)bindings.Count * items.Length;
            if (expandedCount > Configuration.MaximumTemplateExpansions)
            {
                throw Error("operator.resource.limit", "Template expansion exceeds the configured item limit.");
            }

            bindings = bindings.SelectMany(binding => items.Select(item =>
                binding.Add(name, EscapeTemplateValue(item, escape)))).ToList();
        }

        var results = ImmutableArray.CreateBuilder<string>(bindings.Count);
        var placeholder = new Regex(@"\{\{\s*([A-Za-z_][A-Za-z0-9_]*)\s*\}\}",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(Configuration.RegexTimeoutMilliseconds));
        foreach (var binding in bindings)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (template.Length > Configuration.MaximumTemplateOutputCharacters)
            {
                throw Error("operator.resource.limit", "Template exceeds the configured output size limit.");
            }

            MatchCollection matches;
            try
            {
                matches = placeholder.Matches(template);
            }
            catch (RegexMatchTimeoutException)
            {
                throw Error("operator.transform.template.timeout", "Template expansion exceeded its configured time limit.");
            }

            long length = template.Length;
            foreach (Match match in matches)
            {
                if (!binding.TryGetValue(match.Groups[1].Value, out var replacement))
                {
                    throw Error("operator.transform.template.missingValue",
                        $"Template parameter '{match.Groups[1].Value}' was not provided.");
                }

                length += replacement.Length - match.Length;
                if (length > Configuration.MaximumTemplateOutputCharacters)
                {
                    throw Error("operator.resource.limit", "Expanded template exceeds the configured output size limit.");
                }
            }

            string result;
            try
            {
                result = placeholder.Replace(template, match => binding[match.Groups[1].Value]);
            }
            catch (RegexMatchTimeoutException)
            {
                throw Error("operator.transform.template.timeout", "Template expansion exceeded its configured time limit.");
            }

            CheckTextLength(result, "template output");
            results.Add(result);
        }

        return ValueTask.FromResult(hasList
            ? Output("items", new OperatorTextList(results.ToImmutable()))
            : Output("result", new OperatorText(results[0])));
    }

    private static string EscapeTemplateValue(string value, string escape) => escape switch
    {
        "sql-string" => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'",
        "sql-identifier" => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"",
        "json" => JsonSerializer.Serialize(value),
        _ => value
    };
}

internal sealed class HashExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.hash", "operator.transform.hash",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [
        Input("value", OperatorDataType.Text, false),
        Input("values", OperatorDataType.TextList, false),
        Input("source", OperatorDataType.List, false),
        Input("algorithm", OperatorDataType.Text, false),
        Input("encoding", OperatorDataType.Text, false)
    ],
    OperatorDataType.Text, configuration, outputPorts:
    [
        new OperatorPort("result", OperatorDataType.Text, false),
        new OperatorPort("texts", OperatorDataType.TextList, false),
        new OperatorPort("items", OperatorDataType.List, false)
    ])
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var hasValue = execution.Inputs.ContainsKey("value");
        var hasValues = execution.Inputs.ContainsKey("values");
        var hasSource = execution.Inputs.ContainsKey("source");
        if ((hasValue ? 1 : 0) + (hasValues ? 1 : 0) + (hasSource ? 1 : 0) != 1)
        {
            throw Error("operator.transform.hash.input", "Supply exactly one scalar or list input.");
        }

        var values = hasValue
            ? ImmutableArray.Create(Value(execution, "value", OperatorDataType.Text))
            : hasValues
                ? ((OperatorTextList)Value(execution, "values", OperatorDataType.TextList))
                    .Values.Select(value => (OperatorValue)new OperatorText(value)).ToImmutableArray()
                : ((OperatorList)Value(execution, "source", OperatorDataType.List)).Values;
        if (values.Length > Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "Hash input exceeds the configured item limit.");
        }

        var algorithm = Text(execution, "algorithm", Configuration.DefaultHashAlgorithm).Value;
        var encoding = Text(execution, "encoding", Configuration.DefaultHashEncoding).Value;
        var digests = ImmutableArray.CreateBuilder<OperatorText>(values.Length);
        foreach (var value in values)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var text = ValueText(value);
            CheckTextLength(text, "hash input");
            var bytes = Encoding.UTF8.GetBytes(text);
            byte[] digest;
            try
            {
                digest = ComputeDigest(algorithm, bytes);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(bytes);
            }

            try
            {
                var result = EncodeDigest(digest, encoding);
                CheckTextLength(result, "hash output");
                digests.Add(new OperatorText(result));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(digest);
            }
        }

        if (hasValue)
        {
            return ValueTask.FromResult(Output("result", digests[0]));
        }

        return ValueTask.FromResult(hasValues
            ? Output("texts", new OperatorTextList(digests.Select(value => value.Value).ToImmutableArray()))
            : Output("items", new OperatorList(digests.Cast<OperatorValue>().ToImmutableArray())));
    }

    internal static bool IsSupportedAlgorithm(string algorithm) =>
        NormalizeAlgorithm(algorithm) is "MD5" or "SHA1" or "SHA256" or "SHA384" or "SHA512" or "SHA3256" or "SHA3384" or "SHA3512";

    internal static byte[] ComputeDigest(
        string algorithm,
        ReadOnlyMemory<byte> value,
        Option<byte[]> key = default)
    {
        var normalized = NormalizeAlgorithm(algorithm);
        var hasKey = key.Match(() => false, _ => true);
        var supported = normalized switch
        {
            "SHA3256" => SHA3_256.IsSupported && (!hasKey || HMACSHA3_256.IsSupported),
            "SHA3384" => SHA3_384.IsSupported && (!hasKey || HMACSHA3_384.IsSupported),
            "SHA3512" => SHA3_512.IsSupported && (!hasKey || HMACSHA3_512.IsSupported),
            _ => true
        };
        if (!supported)
        {
            throw Error("operator.transform.hash.unsupported", "The requested hash algorithm is unavailable on this host.");
        }

        return key.Match(
            () => normalized switch
            {
                "MD5" => MD5.HashData(value.Span),
                "SHA1" => SHA1.HashData(value.Span),
                "SHA256" => SHA256.HashData(value.Span),
                "SHA384" => SHA384.HashData(value.Span),
                "SHA512" => SHA512.HashData(value.Span),
                "SHA3256" => SHA3_256.HashData(value.Span),
                "SHA3384" => SHA3_384.HashData(value.Span),
                "SHA3512" => SHA3_512.HashData(value.Span),
                _ => throw Error("operator.transform.hash.algorithm", "The requested hash algorithm is unsupported.")
            },
            keyBytes => normalized switch
        {
            "MD5" => HMACMD5.HashData(keyBytes, value.Span),
            "SHA1" => HMACSHA1.HashData(keyBytes, value.Span),
            "SHA256" => HMACSHA256.HashData(keyBytes, value.Span),
            "SHA384" => HMACSHA384.HashData(keyBytes, value.Span),
            "SHA512" => HMACSHA512.HashData(keyBytes, value.Span),
            "SHA3256" => HMACSHA3_256.HashData(keyBytes, value.Span),
            "SHA3384" => HMACSHA3_384.HashData(keyBytes, value.Span),
            "SHA3512" => HMACSHA3_512.HashData(keyBytes, value.Span),
            _ => throw Error("operator.transform.hash.algorithm", "The requested hash algorithm is unsupported.")
        });
    }

    internal static string EncodeDigest(ReadOnlySpan<byte> digest, string encoding) => encoding switch
    {
        "hex" => Convert.ToHexString(digest).ToLowerInvariant(),
        "hex-upper" => Convert.ToHexString(digest),
        "base64" => Convert.ToBase64String(digest),
        "base64url" => Convert.ToBase64String(digest).TrimEnd('=').Replace('+', '-').Replace('/', '_'),
        _ => throw Error("operator.transform.hash.encoding", "Supported encodings are hex, hex-upper, base64, and base64url.")
    };

    private static string NormalizeAlgorithm(string algorithm) =>
        algorithm.Trim().Replace("-", "", StringComparison.Ordinal).ToUpperInvariant();
}

internal sealed class BinaryHashExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.hash-base64", "operator.transform.hash-base64",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [
        Input("value", OperatorDataType.Text),
        Input("algorithm", OperatorDataType.Text, false),
        Input("encoding", OperatorDataType.Text, false)
    ],
    OperatorDataType.Text, configuration, OperatorRetrySafety.Idempotent)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var text = Text(execution, "value").Value;
        var algorithm = Text(execution, "algorithm", Configuration.DefaultHashAlgorithm).Value;
        var encoding = Text(execution, "encoding", Configuration.DefaultHashEncoding).Value;
        CheckTextLength(text, "base64 hash input");
        CheckTextLength(algorithm, "hash algorithm");
        CheckTextLength(encoding, "hash encoding");
        byte[] bytes;
        try
        {
            bytes = Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            throw Error("operator.transform.hash.base64", "The hash input is not valid base64.");
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var digest = HashExecutor.ComputeDigest(algorithm, bytes);
            try
            {
                var result = HashExecutor.EncodeDigest(digest, encoding);
                CheckTextLength(result, "hash output");
                cancellationToken.ThrowIfCancellationRequested();
                return ValueTask.FromResult(Output(new OperatorText(result)));
            }
            finally
            {
                CryptographicOperations.ZeroMemory(digest);
            }
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }
}

internal sealed class HmacExecutor(
    Option<IOperatorSecretStore> secretStore,
    OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.hmac", "operator.transform.hmac",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [
        Input("value", OperatorDataType.Text, false),
        Input("values", OperatorDataType.TextList, false),
        Input("key", OperatorDataType.Secret, false),
        Input("keyText", OperatorDataType.Text, false),
        Input("algorithm", OperatorDataType.Text, false),
        Input("encoding", OperatorDataType.Text, false)
    ],
    OperatorDataType.Text, configuration, OperatorRetrySafety.Never, ["Operator.Read"], outputPorts:
    [
        new OperatorPort("result", OperatorDataType.Text, false),
        new OperatorPort("texts", OperatorDataType.TextList, false)
    ])
{
    public override async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var hasValue = execution.Inputs.ContainsKey("value");
        var hasValues = execution.Inputs.ContainsKey("values");
        if (hasValue == hasValues)
        {
            throw Error("operator.transform.hmac.input", "Supply exactly one scalar or text-list input.");
        }

        var values = hasValue
            ? ImmutableArray.Create(Text(execution, "value").Value)
            : ((OperatorTextList)Value(execution, "values", OperatorDataType.TextList)).Values;
        if (values.Length > Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "HMAC input exceeds the configured item limit.");
        }

        var hasSecret = execution.Inputs.ContainsKey("key");
        var hasTextKey = execution.Inputs.ContainsKey("keyText");
        if (hasSecret == hasTextKey)
        {
            throw Error("operator.transform.hmac.key", "Supply exactly one secret reference or text key.");
        }

        byte[] key;
        if (hasTextKey)
        {
            key = Encoding.UTF8.GetBytes(Text(execution, "keyText").Value);
        }
        else
        {
            var reference = (OperatorSecretReference)Value(execution, "key", OperatorDataType.Secret);
            var resolver = secretStore.Match(
                () => throw Error("operator.transform.hmac.secretStoreUnavailable", "HMAC requires the secret store."),
                value => value);
            Option<ReadOnlyMemory<byte>> resolved;
            try
            {
                resolved = await resolver.ReadAsync(reference, execution.Context, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
                throw Error("operator.transform.hmac.secretUnavailable", "The configured HMAC secret could not be resolved.");
            }

            var resolvedKey = resolved.Match(
                () => throw Error("operator.transform.hmac.secretUnavailable", "The configured HMAC secret could not be resolved."),
                value => value);
            if (resolvedKey.IsEmpty)
            {
                throw Error("operator.transform.hmac.secretUnavailable", "The configured HMAC secret could not be resolved.");
            }

            key = resolvedKey.ToArray();
        }

        try
        {
            var algorithm = Text(execution, "algorithm", Configuration.DefaultHashAlgorithm).Value;
            var encoding = Text(execution, "encoding", Configuration.DefaultHashEncoding).Value;
            var results = ImmutableArray.CreateBuilder<string>(values.Length);
            foreach (var value in values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                CheckTextLength(value, "HMAC input");
                var data = Encoding.UTF8.GetBytes(value);
                byte[] digest;
                try
                {
                    digest = HashExecutor.ComputeDigest(algorithm, data, Some(key));
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(data);
                }

                try
                {
                    var result = HashExecutor.EncodeDigest(digest, encoding);
                    CheckTextLength(result, "HMAC output");
                    results.Add(result);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(digest);
                }
            }

            return hasValue
                ? Output(new OperatorText(results[0]))
                : Output("texts", new OperatorTextList(results.ToImmutable()));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}

internal sealed class ConvertExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.convert", "operator.transform.convert",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [
        Input("value", OperatorDataType.Text, false),
        Input("values", OperatorDataType.TextList, false),
        Input("format", OperatorDataType.Text),
        Input("direction", OperatorDataType.Text)
    ],
    OperatorDataType.Text, configuration, OperatorRetrySafety.Idempotent,
    outputPorts:
    [
        new OperatorPort("result", OperatorDataType.Text, false),
        new OperatorPort("texts", OperatorDataType.TextList, false)
    ])
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly JsonSerializerOptions JsonText = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var hasValue = execution.Inputs.ContainsKey("value");
        if (hasValue == execution.Inputs.ContainsKey("values"))
        {
            throw Error("operator.transform.convert.input", "Supply exactly one of value or values.");
        }

        var format = Text(execution, "format").Value;
        var encode = Text(execution, "direction").Value switch
        {
            "encode" => true,
            "decode" => false,
            _ => throw Error("operator.transform.convert.direction", "Direction must be encode or decode.")
        };
        var inputs = hasValue
            ? ImmutableArray.Create(Text(execution, "value").Value)
            : ((OperatorTextList)Value(execution, "values", OperatorDataType.TextList)).Values;
        if (inputs.Length > Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "Convert input exceeds the configured item limit.");
        }

        var results = ImmutableArray.CreateBuilder<string>(inputs.Length);
        foreach (var text in inputs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CheckTextLength(text, "convert input");
            var converted = Convert(format, encode, text);
            CheckTextLength(converted, "convert output");
            results.Add(converted);
        }

        return ValueTask.FromResult(hasValue
            ? Output("result", new OperatorText(results[0]))
            : Output("texts", new OperatorTextList(results.ToImmutable())));
    }

    internal static string Convert(string format, bool encode, string text)
    {
        try
        {
            return (format, encode) switch
            {
                ("base64", true) => System.Convert.ToBase64String(Encoding.UTF8.GetBytes(text)),
                ("base64", false) => StrictUtf8.GetString(System.Convert.FromBase64String(text.Trim())),
                ("base64url", true) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(text)),
                ("base64url", false) => StrictUtf8.GetString(Base64Url.DecodeFromChars(text.Trim())),
                ("hex", true) => System.Convert.ToHexStringLower(Encoding.UTF8.GetBytes(text)),
                ("hex", false) => StrictUtf8.GetString(System.Convert.FromHexString(text.Trim())),
                ("url", true) => Uri.EscapeDataString(text),
                ("url", false) => Uri.UnescapeDataString(text),
                ("form-url", true) => WebUtility.UrlEncode(text),
                ("form-url", false) => WebUtility.UrlDecode(text),
                ("html", true) => WebUtility.HtmlEncode(text),
                ("html", false) => WebUtility.HtmlDecode(text),
                ("json-string", true) => JsonSerializer.Serialize(text, JsonText)[1..^1],
                ("json-string", false) => JsonSerializer.Deserialize<string>("\"" + text + "\"")!,
                _ => throw Error("operator.transform.convert.format",
                    "Supported formats are base64, base64url, hex, url, form-url, html and json-string.")
            };
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException or JsonException
            or DecoderFallbackException)
        {
            throw Error("operator.transform.convert.invalid", $"The value is not valid {format}.");
        }
    }
}

internal sealed class StringExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.string", "operator.transform.string",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [
            Input("value", OperatorDataType.Text, false),
            Input("values", OperatorDataType.TextList, false),
            Input("source", OperatorDataType.List, false),
        Input("operation", OperatorDataType.Text),
            Input("characters", OperatorDataType.Text, false),
            Input("start", OperatorDataType.Number, false),
            Input("length", OperatorDataType.Number, false),
            Input("search", OperatorDataType.Text, false),
            Input("replacement", OperatorDataType.Text, false),
            Input("ignoreCase", OperatorDataType.Boolean, false),
            Input("pattern", OperatorDataType.Text, false),
            Input("group", OperatorDataType.Text, false),
            Input("all", OperatorDataType.Boolean, false),
            Input("regexTimeoutMs", OperatorDataType.Number, false),
            Input("separator", OperatorDataType.Text, false),
            Input("trimItems", OperatorDataType.Boolean, false),
            Input("removeEmpty", OperatorDataType.Boolean, false),
            Input("width", OperatorDataType.Number, false),
            Input("padChar", OperatorDataType.Text, false),
            Input("count", OperatorDataType.Number, false),
            Input("comparison", OperatorDataType.Text, false),
            Input("form", OperatorDataType.Text, false)
    ],
        OperatorDataType.Text, configuration, outputPorts:
        [
            new OperatorPort("result", OperatorDataType.Text, false),
            new OperatorPort("texts", OperatorDataType.TextList, false),
            new OperatorPort("number", OperatorDataType.Number, false),
            new OperatorPort("numbers", OperatorDataType.List, false),
            new OperatorPort("boolean", OperatorDataType.Boolean, false),
            new OperatorPort("booleans", OperatorDataType.List, false)
        ])
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
            var hasValue = execution.Inputs.ContainsKey("value");
            var hasValues = execution.Inputs.ContainsKey("values");
            var hasSource = execution.Inputs.ContainsKey("source");
            if ((hasValue ? 1 : 0) + (hasValues ? 1 : 0) + (hasSource ? 1 : 0) != 1)
            {
                throw Error("operator.transform.string.input", "Supply exactly one scalar or list input.");
            }

            var isList = !hasValue;
            var input = hasValue
                ? ImmutableArray.Create(Value(execution, "value", OperatorDataType.Text))
                : hasValues
                    ? ((OperatorTextList)Value(execution, "values", OperatorDataType.TextList))
                        .Values.Select(value => (OperatorValue)new OperatorText(value)).ToImmutableArray()
                    : ((OperatorList)Value(execution, "source", OperatorDataType.List)).Values;
            if (input.Length > Configuration.MaximumListItems)
            {
                throw Error("operator.resource.limit", "String input exceeds the configured item limit.");
            }

            var inputTexts = input.Select(ValueText).ToImmutableArray();
            long totalInputLength = 0;
            foreach (var text in inputTexts)
            {
                CheckTextLength(text, "string input");
                totalInputLength += text.Length;
            }
            if (totalInputLength > Configuration.MaximumTextCharacters)
            {
                throw Error("operator.resource.limit", "String input exceeds the configured total text limit.");
            }

        var operation = Text(execution, "operation").Value;
            var ignoreCase = Boolean(execution, "ignoreCase", false);
            var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            var find = Text(execution, "search", "");
            var replacement = Text(execution, "replacement", Configuration.DefaultStringReplacement).Value;
            var separator = Text(execution, "separator", ",").Value;
            var values = ImmutableArray.CreateBuilder<string>();
            var numericValues = ImmutableArray.CreateBuilder<OperatorNumber>();
            var booleanValues = ImmutableArray.CreateBuilder<OperatorBoolean>();
            if (operation == "join")
        {
                return ValueTask.FromResult(Output(new OperatorText(Join(inputTexts, separator, cancellationToken))));
            }

            Option<Regex> regex = None;
            if (operation is "regex-replace" or "regex-extract")
            {
                var pattern = Text(execution, "pattern").Value;
                if (pattern.Length == 0 || pattern.Length > Configuration.MaximumRegexPatternCharacters)
                {
                    throw Error("operator.transform.string.pattern", "A non-empty regex pattern within the configured limit is required.");
                }

                var timeout = IntegerInput(execution, "regexTimeoutMs", Configuration.RegexTimeoutMilliseconds);
                if (timeout < 1 || timeout > Configuration.RegexTimeoutMilliseconds)
                {
                    throw Error("operator.transform.string.timeout", "Regex timeout exceeds the configured limit.");
                }

                try
                {
                    regex = Some(new Regex(pattern,
                        RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None),
                        TimeSpan.FromMilliseconds(timeout)));
                }
                catch (ArgumentException exception)
                {
                    throw Error("operator.transform.string.pattern", $"Invalid regular expression: {exception.Message}");
                }
            }

            Regex ActiveRegex() => regex.Match(
                () => throw Error("operator.transform.string.pattern", "A regex is required for this operation."),
                value => value);

            try
            {
                foreach (var text in inputTexts)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (operation == "split")
                    {
                        AddSplit(values, text, separator,
                            Boolean(execution, "trimItems", false),
                            Boolean(execution, "removeEmpty", false),
                            cancellationToken);
                        continue;
                    }

                    if (operation == "regex-extract")
                    {
                        var group = Text(execution, "group", "0").Value;
                        var all = Boolean(execution, "all", false);
                        var matched = false;
                        foreach (Match match in ActiveRegex().Matches(text))
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var selectedGroup = int.TryParse(group, NumberStyles.None, CultureInfo.InvariantCulture, out var groupIndex)
                                ? match.Groups[groupIndex]
                                : match.Groups[group];
                            if (selectedGroup.Success)
                            {
                                AddText(values, selectedGroup.Value);
                                matched = true;
                            }

                            if (!all)
                            {
                                break;
                            }
                        }

                        if (!matched && !isList && !all)
                        {
                            throw Error("operator.transform.string.nullOutputUnsupported",
                                "A scalar regex extraction with no match cannot be represented by OperatorValue.");
                        }

                        continue;
                    }

                    if (operation is "contains" or "starts-with" or "ends-with" or "equals")
                    {
                        var compareText = Text(execution, "comparison").Value;
                        var result = operation switch
                        {
                            "contains" => text.Contains(compareText, comparison),
                            "starts-with" => text.StartsWith(compareText, comparison),
                            "ends-with" => text.EndsWith(compareText, comparison),
                            _ => text.Equals(compareText, comparison)
                        };
                        booleanValues.Add(new OperatorBoolean(result));
                        continue;
                    }

                    if (operation is "length" or "index-of")
                    {
                        var result = operation == "length"
                            ? new StringInfo(text).LengthInTextElements
                            : text.IndexOf(Text(execution, "comparison").Value, comparison);
                        numericValues.Add(new OperatorNumber(result));
                        continue;
                    }

                    var resultText = operation switch
                    {
                        "upper" => text.ToUpperInvariant(),
                        "lower" => text.ToLowerInvariant(),
                        "trim" => Trim(text, execution, 0),
                        "trim-start" => Trim(text, execution, 1),
                        "trim-end" => Trim(text, execution, 2),
                        "capitalize" => Capitalize(text),
                        "substring" => Substring(text, IntegerInput(execution, "start", 0), OptionalIntegerInput(execution, "length")),
                        "left" => text[..Math.Min(text.Length, RequiredIntegerInput(execution, "length"))],
                        "right" => text[Math.Max(0, text.Length - RequiredIntegerInput(execution, "length"))..],
                        "replace" => Replace(text, find.Value, replacement, comparison, cancellationToken),
                        "regex-replace" => RegexReplace(text, ActiveRegex(), replacement, cancellationToken),
                        "pad-start" => Pad(text, execution, true),
                        "pad-end" => Pad(text, execution, false),
                        "repeat" => Repeat(text, RequiredIntegerInput(execution, "count")),
                        "reverse" => Reverse(text, cancellationToken),
                        "normalize" => Normalize(text, Text(execution, "form", "nfc").Value),
                        "remove-diacritics" => RemoveDiacritics(text),
                        _ => throw Error("operator.transform.string.operation", "The requested string operation is unsupported.")
                    };
                    AddText(values, resultText);
                }
            }
            catch (RegexMatchTimeoutException)
            {
                throw Error("operator.transform.string.timeout", "Regular expression exceeded its configured time limit.");
            }
            catch (ArgumentException exception)
            {
                throw Error("operator.transform.string.invalid", $"String operation could not be completed: {exception.Message}");
            }
            catch (FormatException exception)
            {
                throw Error("operator.transform.string.invalid", $"String operation could not be completed: {exception.Message}");
            }
            catch (OverflowException exception)
            {
                throw Error("operator.transform.string.invalid", $"String operation could not be completed: {exception.Message}");
            }

            if (operation == "split" || operation == "regex-extract" && (isList || Boolean(execution, "all", false)))
            {
                return ValueTask.FromResult(Output("texts", new OperatorTextList(values.ToImmutable())));
            }

            if (operation is "contains" or "starts-with" or "ends-with" or "equals")
            {
                return ValueTask.FromResult(isList
                    ? Output("booleans", new OperatorList(booleanValues.Cast<OperatorValue>().ToImmutableArray()))
                    : Output("boolean", booleanValues[0]));
            }

            if (operation is "length" or "index-of")
            {
                return ValueTask.FromResult(isList
                    ? Output("numbers", new OperatorList(numericValues.Cast<OperatorValue>().ToImmutableArray()))
                    : Output("number", numericValues[0]));
            }

            return ValueTask.FromResult(isList
                ? Output("texts", new OperatorTextList(values.ToImmutable()))
                : Output("result", new OperatorText(values[0])));
    }

        private bool Boolean(OperatorNodeExecution execution, string name, bool fallback) =>
            execution.Inputs.TryGetValue(name, out var value)
                ? value is OperatorBoolean flag
                    ? flag.Value
                    : throw Error("operator.input.invalid", $"Input '{name}' must be boolean.")
                : fallback;

        private int IntegerInput(OperatorNodeExecution execution, string name, int fallback)
    {
            var value = Number(execution, name, fallback).Value;
            if (value != decimal.Truncate(value) || value is < int.MinValue or > int.MaxValue)
        {
                throw Error("operator.transform.string.number", $"Input '{name}' must be a whole 32-bit number.");
        }

            return (int)value;
        }

        private Option<int> OptionalIntegerInput(OperatorNodeExecution execution, string name) =>
            execution.Inputs.ContainsKey(name)
                ? Some(IntegerInput(execution, name, 0))
                : None;

        private int RequiredIntegerInput(OperatorNodeExecution execution, string name)
        {
            if (!execution.Inputs.ContainsKey(name))
        {
                throw Error("operator.input.missing", $"Input '{name}' is required for this operation.");
        }

            return IntegerInput(execution, name, 0);
        }

        private void AddText(ImmutableArray<string>.Builder output, string value)
        {
            CheckTextLength(value, "string output");
            if (output.Count >= Configuration.MaximumListItems)
        {
                throw Error("operator.resource.limit", "String output exceeds the configured item limit.");
        }

            output.Add(value);
    }

        private void AddSplit(
            ImmutableArray<string>.Builder output,
            string value,
            string separator,
            bool trimItems,
            bool removeEmpty,
            CancellationToken cancellationToken)
    {
            if (separator.Length == 0)
            {
                throw Error("operator.transform.string.separator", "Split separator cannot be empty.");
            }

            var offset = 0;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var index = value.IndexOf(separator, offset, StringComparison.Ordinal);
                var part = index < 0
                    ? value[offset..]
                    : value.Substring(offset, index - offset);
                if (trimItems)
                {
                    part = part.Trim();
                }

                if (!removeEmpty || part.Length > 0)
                {
                    AddText(output, part);
                }

                if (index < 0)
                {
                    return;
                }

                offset = index + separator.Length;
            }
        }

        private string Join(ImmutableArray<string> values, string separator, CancellationToken cancellationToken)
        {
            var result = new StringBuilder();
            for (var index = 0; index < values.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var value = values[index];
                var extra = value.Length + (index == 0 ? 0 : separator.Length);
                if (result.Length + (long)extra > Configuration.MaximumTextCharacters)
                {
                    throw Error("operator.resource.limit", "Joined text exceeds the configured output limit.");
                }

                if (index > 0)
                {
                    result.Append(separator);
                }

                result.Append(value);
            }

            return result.ToString();
        }

        private string Replace(string value, string search, string replacement, StringComparison comparison, CancellationToken token)
        {
            if (search.Length == 0)
            {
                throw Error("operator.transform.string.search", "Replace search text cannot be empty.");
            }

            CheckTextLength(replacement, "replacement");
            var result = new StringBuilder();
            var offset = 0;
            while (offset < value.Length)
            {
                token.ThrowIfCancellationRequested();
                var index = value.IndexOf(search, offset, comparison);
                var copied = index < 0 ? value.Length - offset : index - offset;
                var append = copied + (index < 0 ? 0 : replacement.Length);
                if (result.Length + (long)append > Configuration.MaximumTextCharacters)
                {
                    throw Error("operator.resource.limit", "String replacement exceeds the configured output limit.");
                }

                result.Append(value, offset, copied);
                if (index < 0)
                {
                    break;
                }

                result.Append(replacement);
                offset = index + search.Length;
            }

            return result.ToString();
        }

        private string RegexReplace(string value, Regex regex, string replacement, CancellationToken token)
        {
            var result = new StringBuilder();
            var offset = 0;
            foreach (Match match in regex.Matches(value))
            {
                token.ThrowIfCancellationRequested();
                var expanded = match.Result(replacement);
                var appendLength = match.Index - offset + (long)expanded.Length;
                if (result.Length + appendLength > Configuration.MaximumTextCharacters)
                {
                    throw Error("operator.resource.limit", "Regex replacement exceeds the configured output limit.");
                }

                result.Append(value, offset, match.Index - offset);
                result.Append(expanded);
                offset = match.Index + match.Length;
            }

            if (result.Length + (long)value.Length - offset > Configuration.MaximumTextCharacters)
            {
                throw Error("operator.resource.limit", "Regex replacement exceeds the configured output limit.");
            }

            result.Append(value, offset, value.Length - offset);
            return result.ToString();
        }

        private string Trim(string value, OperatorNodeExecution execution, int mode)
        {
            if (!execution.Inputs.TryGetValue("characters", out var characterValue))
            {
                return mode switch
                {
                    0 => value.Trim(),
                    1 => value.TrimStart(),
                    _ => value.TrimEnd()
                };
            }

            if (characterValue is not OperatorText characters || characters.Value.Length == 0)
            {
                throw Error("operator.transform.string.characters", "Trim characters must be non-empty text.");
            }

            var chars = characters.Value.ToCharArray();
            return mode switch
            {
                0 => value.Trim(chars),
                1 => value.TrimStart(chars),
                _ => value.TrimEnd(chars)
            };
        }

        private string Pad(string value, OperatorNodeExecution execution, bool start)
        {
            var width = RequiredIntegerInput(execution, "width");
            if (width < 0 || width > Configuration.MaximumTextCharacters)
            {
                throw Error("operator.resource.limit", "Padding width exceeds the configured limit.");
            }

            var padChar = Text(execution, "padChar", " ").Value;
            if (padChar.Length != 1)
            {
                throw Error("operator.transform.string.padChar", "Padding character must be exactly one character.");
            }

            return start ? value.PadLeft(width, padChar[0]) : value.PadRight(width, padChar[0]);
        }

        private string Repeat(string value, int count)
        {
            if (count < 0 || count > Configuration.MaximumStringRepeatCount
                || (long)value.Length * count > Configuration.MaximumTextCharacters)
            {
                throw Error("operator.resource.limit", "String repetition exceeds a configured limit.");
            }

            return string.Concat(Enumerable.Repeat(value, count));
        }

        private string Normalize(string value, string form) =>
            value.Normalize(form switch
            {
                "nfc" => NormalizationForm.FormC,
                "nfd" => NormalizationForm.FormD,
                "nfkc" => NormalizationForm.FormKC,
                "nfkd" => NormalizationForm.FormKD,
                _ => throw Error("operator.transform.string.form", "Normalization form must be nfc, nfd, nfkc, or nfkd.")
            });

        private static string Capitalize(string value)
        {
            if (value.Length == 0)
            {
                return value;
            }

            var element = StringInfo.GetNextTextElement(value);
            return element.ToUpperInvariant() + value[element.Length..];
        }

        private static string Substring(string value, int start, Option<int> length)
        {
            var offset = (int)Math.Clamp(start < 0 ? (long)value.Length + start : start, 0, value.Length);
            var requested = length.GetOrElse(value.Length);
            var count = (int)Math.Clamp(requested, 0, value.Length - offset);
            return value.Substring(offset, count);
        }

        private static string Reverse(string value, CancellationToken cancellationToken)
        {
            var elements = StringInfo.GetTextElementEnumerator(value);
            var parts = new List<string>();
            while (elements.MoveNext())
            {
                cancellationToken.ThrowIfCancellationRequested();
                parts.Add(elements.GetTextElement());
            }

            parts.Reverse();
            return string.Concat(parts);
        }

        private static string RemoveDiacritics(string value) =>
            string.Concat(value.Normalize(NormalizationForm.FormD).EnumerateRunes()
                .Where(rune => Rune.GetUnicodeCategory(rune) != UnicodeCategory.NonSpacingMark)
                .Select(rune => rune.ToString())).Normalize();
    }

internal sealed class DateTimeTransformExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.datetime", "operator.transform.datetime",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [
        Input("value", OperatorDataType.Text, false),
        Input("values", OperatorDataType.TextList, false),
        Input("operation", OperatorDataType.Text),
        Input("inputFormat", OperatorDataType.Text, false),
        Input("timeZone", OperatorDataType.Text, false),
        Input("format", OperatorDataType.Text, false),
        Input("onInvalid", OperatorDataType.Text, false),
        Input("amount", OperatorDataType.Number, false),
        Input("unit", OperatorDataType.Text, false),
        Input("part", OperatorDataType.Text, false),
        Input("other", OperatorDataType.Text, false),
        Input("absolute", OperatorDataType.Boolean, false),
        Input("comparison", OperatorDataType.Text, false),
        Input("from", OperatorDataType.Text, false),
        Input("to", OperatorDataType.Text, false),
        Input("inclusive", OperatorDataType.Boolean, false)
    ],
    OperatorDataType.Text, configuration, outputPorts:
    [
        new OperatorPort("result", OperatorDataType.Text, false),
        new OperatorPort("texts", OperatorDataType.TextList, false),
        new OperatorPort("number", OperatorDataType.Number, false),
        new OperatorPort("numbers", OperatorDataType.List, false),
        new OperatorPort("boolean", OperatorDataType.Boolean, false),
        new OperatorPort("booleans", OperatorDataType.List, false)
    ])
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var hasValue = execution.Inputs.ContainsKey("value");
        var hasValues = execution.Inputs.ContainsKey("values");
        if (hasValue == hasValues)
        {
            throw Error("operator.transform.datetime.input", "Supply exactly one scalar or text-list input.");
        }

        var isList = hasValues;
        var inputs = hasValue
            ? ImmutableArray.Create(Text(execution, "value").Value)
            : ((OperatorTextList)Value(execution, "values", OperatorDataType.TextList)).Values;
        if (inputs.Length > Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "Date/time input exceeds the configured item limit.");
        }

        var operation = Text(execution, "operation").Value;
        var inputFormat = Text(execution, "inputFormat", "iso").Value;
        var outputFormat = Text(execution, "format", Configuration.DefaultDateTimeFormat).Value;
        if (inputFormat.Length > Configuration.MaximumDateTimeFormatCharacters
            || outputFormat.Length > Configuration.MaximumDateTimeFormatCharacters)
        {
            throw Error("operator.resource.limit", "Date/time format exceeds the configured character limit.");
        }

        TimeZoneInfo zone;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(Text(execution, "timeZone", "UTC").Value);
        }
        catch (TimeZoneNotFoundException exception)
        {
            throw Error("operator.transform.datetime.timeZone", $"Unknown time zone: {exception.Message}");
        }
        catch (InvalidTimeZoneException exception)
        {
            throw Error("operator.transform.datetime.timeZone", $"Invalid time zone: {exception.Message}");
        }

        var onInvalid = Text(execution, "onInvalid", "error").Value;
        if (onInvalid is not ("error" or "null"))
        {
            throw Error("operator.transform.datetime.invalidPolicy", "onInvalid must be 'error' or 'null'.");
        }

        var outputTexts = ImmutableArray.CreateBuilder<string>();
        var outputNumbers = ImmutableArray.CreateBuilder<OperatorNumber>();
        var outputBooleans = ImmutableArray.CreateBuilder<OperatorBoolean>();
        foreach (var item in inputs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DateTimeOffset date;
            try
            {
                date = TimeZoneInfo.ConvertTime(Parse(item, inputFormat), zone);
            }
            catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException)
            {
                if (operation == "isValid")
                {
                    outputBooleans.Add(new OperatorBoolean(false));
                    continue;
                }

                if (onInvalid == "null" && isList)
                {
                    continue;
                }

                if (onInvalid == "null")
                {
                    throw Error("operator.transform.datetime.nullUnsupported",
                        "A scalar null result cannot be represented by OperatorValue.");
                }

                throw Error("operator.transform.datetime.invalid", "Input is not a valid date/time.");
            }

            try
            {
                switch (operation)
                {
                    case "isValid":
                        outputBooleans.Add(new OperatorBoolean(true));
                        break;
                    case "parse":
                    case "format":
                    case "convert":
                        AddFormatted(date, outputFormat, outputTexts, outputNumbers);
                        break;
                    case "add":
                    case "subtract":
                        var amount = Number(execution, "amount", 0).Value;
                        if (operation == "subtract")
                        {
                            amount = -amount;
                        }

                        AddFormatted(Add(date, amount, Text(execution, "unit").Value, zone),
                            outputFormat, outputTexts, outputNumbers);
                        break;
                    case "startOf":
                    case "endOf":
                        var boundaryUnit = Text(execution, "unit").Value;
                        var start = Start(date.DateTime, boundaryUnit);
                        var boundary = operation == "startOf"
                            ? start
                            : Next(start, boundaryUnit).AddTicks(-1);
                        AddFormatted(Local(boundary, zone), outputFormat, outputTexts, outputNumbers);
                        break;
                    case "part":
                        outputNumbers.Add(new OperatorNumber(Part(date, Text(execution, "part", "year").Value)));
                        break;
                    case "diff":
                        var other = Parse(Text(execution, "other").Value, inputFormat);
                        outputNumbers.Add(new OperatorNumber(Difference(date, TimeZoneInfo.ConvertTime(other, zone),
                            Text(execution, "unit").Value, Boolean(execution, "absolute", false), zone)));
                        break;
                    case "compare":
                        var comparisonDate = Parse(Text(execution, "other").Value, inputFormat);
                        outputBooleans.Add(new OperatorBoolean(Compare(date, comparisonDate,
                            Text(execution, "comparison", "eq").Value)));
                        break;
                    case "between":
                        var from = Parse(Text(execution, "from").Value, inputFormat);
                        var to = Parse(Text(execution, "to").Value, inputFormat);
                        outputBooleans.Add(new OperatorBoolean(Between(date, from, to,
                            Boolean(execution, "inclusive", true))));
                        break;
                    default:
                        throw Error("operator.transform.datetime.operation", "Date/time operation is unsupported.");
                }
            }
            catch (Exception exception) when (exception is FormatException or ArgumentException or OverflowException or TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                throw Error("operator.transform.datetime.invalid", "Date/time operation could not be completed.");
            }
        }

        if (operation is "isValid" or "compare" or "between")
        {
            return ValueTask.FromResult(isList
                ? Output("booleans", new OperatorList(outputBooleans.Cast<OperatorValue>().ToImmutableArray()))
                : Output("boolean", outputBooleans[0]));
        }

        if (operation is "part" or "diff")
        {
            return ValueTask.FromResult(isList
                ? Output("numbers", new OperatorList(outputNumbers.Cast<OperatorValue>().ToImmutableArray()))
                : Output("number", outputNumbers[0]));
        }

        if (outputNumbers.Count > 0)
        {
            return ValueTask.FromResult(isList
                ? Output("numbers", new OperatorList(outputNumbers.Cast<OperatorValue>().ToImmutableArray()))
                : Output("number", outputNumbers[0]));
        }

        return ValueTask.FromResult(isList
            ? Output("texts", new OperatorTextList(outputTexts.ToImmutable()))
            : Output("result", new OperatorText(outputTexts[0])));
    }

    private void AddFormatted(
        DateTimeOffset date,
        string format,
        ImmutableArray<string>.Builder texts,
        ImmutableArray<OperatorNumber>.Builder numbers)
    {
        if (format is "unix" or "unixms")
        {
            numbers.Add(new OperatorNumber(format == "unix"
                ? date.ToUnixTimeSeconds()
                : date.ToUnixTimeMilliseconds()));
            return;
        }

        string result;
        try
        {
            result = date.ToString(format, CultureInfo.InvariantCulture);
        }
        catch (FormatException exception)
        {
            throw Error("operator.transform.datetime.format", $"Invalid date/time format: {exception.Message}");
        }

        CheckTextLength(result, "date/time output");
        if (texts.Count + numbers.Count >= Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "Date/time output exceeds the configured item limit.");
        }

        texts.Add(result);
    }

    private static DateTimeOffset Parse(string input, string format)
    {
        if (format is "unix" or "unixms")
        {
            var number = decimal.Parse(input, NumberStyles.Float, CultureInfo.InvariantCulture);
            var ticks = checked((long)(number * (format == "unix"
                ? TimeSpan.TicksPerSecond
                : TimeSpan.TicksPerMillisecond)));
            return DateTimeOffset.UnixEpoch.AddTicks(ticks);
        }

        return format == "iso"
            ? DateTimeOffset.Parse(input, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal)
            : DateTimeOffset.ParseExact(input, format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);
    }

    private static DateTimeOffset Local(DateTime value, TimeZoneInfo zone)
    {
        var local = DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local))
        {
            throw new ArgumentException("Local date/time falls in an invalid daylight-saving interval.");
        }

        return new DateTimeOffset(local, zone.GetUtcOffset(local));
    }

    private static DateTimeOffset Add(DateTimeOffset date, decimal amount, string unit, TimeZoneInfo zone)
    {
        if (unit is "years" or "months")
        {
            if (decimal.Truncate(amount) != amount)
            {
                throw new ArgumentException("Calendar increments must be whole numbers.");
            }

            return Local(unit == "years"
                ? date.DateTime.AddYears(checked((int)amount))
                : date.DateTime.AddMonths(checked((int)amount)), zone);
        }

        var days = unit switch
        {
            "weeks" => Some(amount * 7),
            "days" => Some(amount),
            _ => None
        };
        if (days.Match(() => false, _ => true))
        {
            return Local(date.DateTime.AddDays((double)days.GetOrElse(0)), zone);
        }

        var ticks = checked((long)(amount * (unit switch
        {
            "hours" => TimeSpan.TicksPerHour,
            "minutes" => TimeSpan.TicksPerMinute,
            "seconds" => TimeSpan.TicksPerSecond,
            "milliseconds" => TimeSpan.TicksPerMillisecond,
            _ => throw new ArgumentException("Unsupported date/time unit.")
        })));
        return TimeZoneInfo.ConvertTime(date.AddTicks(ticks), zone);
    }

    private static DateTime Start(DateTime value, string unit) => unit switch
    {
        "year" => new DateTime(value.Year, 1, 1),
        "quarter" => new DateTime(value.Year, (value.Month - 1) / 3 * 3 + 1, 1),
        "month" => new DateTime(value.Year, value.Month, 1),
        "week" => value.Date.AddDays(-((int)value.DayOfWeek + 6) % 7),
        "day" => value.Date,
        "hour" => new DateTime(value.Year, value.Month, value.Day, value.Hour, 0, 0),
        "minute" => new DateTime(value.Year, value.Month, value.Day, value.Hour, value.Minute, 0),
        _ => throw new ArgumentException("Unsupported date/time boundary.")
    };

    private static DateTime Next(DateTime value, string unit) => unit switch
    {
        "year" => value.AddYears(1),
        "quarter" => value.AddMonths(3),
        "month" => value.AddMonths(1),
        "week" => value.AddDays(7),
        "day" => value.AddDays(1),
        "hour" => value.AddHours(1),
        "minute" => value.AddMinutes(1),
        _ => throw new ArgumentException("Unsupported date/time boundary.")
    };

    private static int Part(DateTimeOffset value, string part) => part switch
    {
        "year" => value.Year,
        "quarter" => (value.Month - 1) / 3 + 1,
        "month" => value.Month,
        "day" => value.Day,
        "hour" => value.Hour,
        "minute" => value.Minute,
        "second" => value.Second,
        "millisecond" => value.Millisecond,
        "dayOfWeek" => ((int)value.DayOfWeek + 6) % 7 + 1,
        "dayOfYear" => value.DayOfYear,
        "isoWeek" => ISOWeek.GetWeekOfYear(value.DateTime),
        "isoYear" => ISOWeek.GetYear(value.DateTime),
        _ => throw new ArgumentException("Unsupported date/time part.")
    };

    private static decimal Difference(DateTimeOffset input, DateTimeOffset other, string unit, bool absolute, TimeZoneInfo zone)
    {
        if (unit is "years" or "months")
        {
            var count = unit == "years"
                ? input.Year - other.Year
                : (input.Year - other.Year) * 12 + input.Month - other.Month;
            var boundary = Local(unit == "years"
                ? other.DateTime.AddYears(count)
                : other.DateTime.AddMonths(count), zone);
            if (input >= other && boundary > input)
            {
                count--;
            }
            else if (input < other && boundary < input)
            {
                count++;
            }

            return absolute ? Math.Abs(count) : count;
        }

        var duration = input - other;
        var result = unit switch
        {
            "weeks" => (decimal)(duration.TotalDays / 7),
            "days" => (decimal)duration.TotalDays,
            "hours" => (decimal)duration.TotalHours,
            "minutes" => (decimal)duration.TotalMinutes,
            "seconds" => (decimal)duration.TotalSeconds,
            "milliseconds" => (decimal)duration.TotalMilliseconds,
            _ => throw new ArgumentException("Unsupported date/time difference unit.")
        };
        return absolute ? Math.Abs(result) : result;
    }

    private static bool Compare(DateTimeOffset input, DateTimeOffset other, string operation) => operation switch
    {
        "lt" => input < other,
        "le" => input <= other,
        "eq" => input == other,
        "ne" => input != other,
        "ge" => input >= other,
        "gt" => input > other,
        _ => throw new ArgumentException("Unsupported date/time comparison.")
    };

    private static bool Between(DateTimeOffset value, DateTimeOffset from, DateTimeOffset to, bool inclusive) =>
        inclusive ? value >= from && value <= to : value > from && value < to;

    private bool Boolean(OperatorNodeExecution execution, string name, bool fallback) =>
        execution.Inputs.TryGetValue(name, out var value)
            ? value is OperatorBoolean flag
                ? flag.Value
                : throw Error("operator.input.invalid", $"Input '{name}' must be boolean.")
            : fallback;
}

internal sealed class DateTimeAddExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.datetime.add", "operator.transform.datetime.add",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [Input("value", OperatorDataType.DateTime), Input("amount", OperatorDataType.Number), Input("unit", OperatorDataType.Text)],
    OperatorDataType.DateTime, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var value = ((OperatorDateTime)Value(execution, "value", OperatorDataType.DateTime)).Value;
        var amount = Number(execution, "amount", 0).Value;
        var unit = Text(execution, "unit").Value;
        try
        {
            var result = unit switch
            {
                "years" => value.AddYears(WholeAmount(amount)),
                "months" => value.AddMonths(WholeAmount(amount)),
                "days" => value.AddDays((double)amount),
                "hours" => value.AddHours((double)amount),
                "minutes" => value.AddMinutes((double)amount),
                "seconds" => value.AddSeconds((double)amount),
                _ => throw Error("operator.transform.datetime.unit", "Supported units are years, months, days, hours, minutes, and seconds.")
            };
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Output(new OperatorDateTime(result)));
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw Error("operator.transform.datetime.range", $"Date/time result is out of range: {exception.Message}");
        }
    }

    private static int WholeAmount(decimal amount)
    {
        if (amount != decimal.Truncate(amount) || amount is < int.MinValue or > int.MaxValue)
        {
            throw Error("operator.transform.datetime.amount", "Year and month amounts must be whole 32-bit integers.");
        }

        return (int)amount;
    }
}

internal sealed class DateAddExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.date.add", "operator.transform.date.add",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [Input("value", OperatorDataType.Date), Input("amount", OperatorDataType.Number), Input("unit", OperatorDataType.Text)],
    OperatorDataType.Date, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var value = ((OperatorDate)Value(execution, "value", OperatorDataType.Date)).Value;
        var amount = Number(execution, "amount", 0).Value;
        var unit = Text(execution, "unit").Value;
        try
        {
            var result = unit switch
            {
                "years" => value.AddYears(WholeAmount(amount)),
                "months" => value.AddMonths(WholeAmount(amount)),
                "days" => value.AddDays(WholeAmount(amount)),
                _ => throw Error("operator.transform.date.unit", "Supported date units are years, months, and days.")
            };
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Output(new OperatorDate(result)));
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw Error("operator.transform.date.range", $"Date result is out of range: {exception.Message}");
        }
    }

    private static int WholeAmount(decimal amount)
    {
        if (amount != decimal.Truncate(amount) || amount is < int.MinValue or > int.MaxValue)
        {
            throw Error("operator.transform.date.amount", "Date amounts must be whole 32-bit integers.");
        }

        return (int)amount;
    }
}

internal sealed class DateFormatExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.date.format", "operator.transform.date.format",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [Input("value", OperatorDataType.Date), Input("format", OperatorDataType.Text, false)],
    OperatorDataType.Text, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var value = ((OperatorDate)Value(execution, "value", OperatorDataType.Date)).Value;
        var format = Text(execution, "format", Configuration.DefaultDateTimeFormat).Value;
        if (format.Length > Configuration.MaximumDateTimeFormatCharacters)
        {
            throw Error("operator.resource.limit", "Date format exceeds the configured character limit.");
        }

        try
        {
            var result = value.ToString(format, CultureInfo.InvariantCulture);
            CheckTextLength(result, "date output");
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Output(new OperatorText(result)));
        }
        catch (FormatException exception)
        {
            throw Error("operator.transform.date.format", $"Invalid date format: {exception.Message}");
        }
    }
}

internal sealed class TimeAddExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.time.add", "operator.transform.time.add",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [Input("value", OperatorDataType.Time), Input("amount", OperatorDataType.Number), Input("unit", OperatorDataType.Text)],
    OperatorDataType.Time, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var value = ((OperatorTime)Value(execution, "value", OperatorDataType.Time)).Value;
        var amount = Number(execution, "amount", 0).Value;
        var unit = Text(execution, "unit").Value;
        try
        {
            var result = unit switch
            {
                "hours" => value.AddHours((double)amount),
                "minutes" => value.AddMinutes((double)amount),
                "seconds" => value.Add(TimeSpan.FromSeconds((double)amount)),
                _ => throw Error("operator.transform.time.unit", "Supported time units are hours, minutes, and seconds.")
            };
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Output(new OperatorTime(result)));
        }
        catch (ArgumentOutOfRangeException exception)
        {
            throw Error("operator.transform.time.range", $"Time result is out of range: {exception.Message}");
        }
        catch (OverflowException exception)
        {
            throw Error("operator.transform.time.range", $"Time result is out of range: {exception.Message}");
        }
    }
}

internal sealed class TimeFormatExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.time.format", "operator.transform.time.format",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [Input("value", OperatorDataType.Time), Input("format", OperatorDataType.Text, false)],
    OperatorDataType.Text, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var value = ((OperatorTime)Value(execution, "value", OperatorDataType.Time)).Value;
        var format = Text(execution, "format", Configuration.DefaultDateTimeFormat).Value;
        if (format.Length > Configuration.MaximumDateTimeFormatCharacters)
        {
            throw Error("operator.resource.limit", "Time format exceeds the configured character limit.");
        }

        try
        {
            var result = value.ToString(format, CultureInfo.InvariantCulture);
            CheckTextLength(result, "time output");
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Output(new OperatorText(result)));
        }
        catch (FormatException exception)
        {
            throw Error("operator.transform.time.format", $"Invalid time format: {exception.Message}");
        }
    }
}

internal sealed class DateTimeFormatExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.datetime.format", "operator.transform.datetime.format",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [Input("value", OperatorDataType.DateTime), Input("format", OperatorDataType.Text, false)],
    OperatorDataType.Text, configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var value = ((OperatorDateTime)Value(execution, "value", OperatorDataType.DateTime)).Value;
        var format = Text(execution, "format", Configuration.DefaultDateTimeFormat).Value;
        if (format.Length > Configuration.MaximumDateTimeFormatCharacters)
        {
            throw Error("operator.resource.limit", "Date/time format exceeds the configured character limit.");
        }

        try
        {
            var result = value.ToString(format, CultureInfo.InvariantCulture);
            CheckTextLength(result, "date/time output");
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Output(new OperatorText(result)));
        }
        catch (FormatException exception)
        {
            throw Error("operator.transform.datetime.format", $"Invalid date/time format: {exception.Message}");
        }
    }
}

internal sealed class CalculateExecutor(OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
    "operator.transform.calculate", "operator.transform.calculate",
    OperatorNodeKind.Transformer, OperatorStage.DataCollection,
    [
        Input("expression", OperatorDataType.Text),
        Input("variables", OperatorDataType.TextList, false),
        Input("parameters", OperatorDataType.Object, false),
        Input("decimals", OperatorDataType.Number, false),
        Input("output", OperatorDataType.Text, false)
    ],
    OperatorDataType.Number, configuration, outputPorts:
    [
        new OperatorPort("result", OperatorDataType.Number, false),
        new OperatorPort("text", OperatorDataType.Text, false),
        new OperatorPort("boolean", OperatorDataType.Boolean, false),
        new OperatorPort("numbers", OperatorDataType.List, false),
        new OperatorPort("texts", OperatorDataType.TextList, false),
        new OperatorPort("booleans", OperatorDataType.List, false),
        new OperatorPort("items", OperatorDataType.List, false)
    ])
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var expression = Text(execution, "expression").Value;
        CheckTextLength(expression, "calculation expression");
        if (expression.Length > Configuration.MaximumCalculationExpressionCharacters)
        {
            throw Error("operator.resource.limit", "Calculation expression exceeds the configured character limit.");
        }

        var parameters = ImmutableDictionary.CreateBuilder<string, OperatorValue>(StringComparer.Ordinal);
        if (execution.Inputs.TryGetValue("variables", out var input))
        {
            if (input is not OperatorTextList fields)
            {
                throw Error("operator.input.invalid", "Input 'variables' must be a text list.");
            }

            if (fields.Values.Length > Configuration.MaximumCalculationVariables)
            {
                throw Error("operator.resource.limit", "Calculation variable count exceeds the configured limit.");
            }

            long variablesLength = 0;
            foreach (var binding in fields.Values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                CheckTextLength(binding, "calculation variable");
                variablesLength += binding.Length;
                if (variablesLength > Configuration.MaximumTextCharacters)
                {
                    throw Error("operator.resource.limit", "Calculation variables exceed the configured total text limit.");
                }

                var separator = binding.IndexOf('=');
                if (separator <= 0
                    || !decimal.TryParse(binding.AsSpan(separator + 1), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out var numeric)
                    || !parameters.TryAdd(binding[..separator], new OperatorNumber(numeric)))
                {
                    throw Error("operator.transform.calculate.variables", "Calculation variables must be unique 'name=number' text entries.");
                }
            }
        }

        if (execution.Inputs.TryGetValue("parameters", out var parameterValue))
        {
            if (parameterValue is not OperatorObject parameterObject)
            {
                throw Error("operator.input.invalid", "Input 'parameters' must be an object.");
            }

            if (parameters.Count + parameterObject.Values.Count > Configuration.MaximumCalculationVariables)
            {
                throw Error("operator.resource.limit", "Calculation variable count exceeds the configured limit.");
            }

            foreach (var (name, value) in parameterObject.Values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!parameters.TryAdd(name, value))
                {
                    throw Error("operator.transform.calculate.variables", "Calculation parameter names must be unique.");
                }
            }
        }

        if (parameters.Count > Configuration.MaximumCalculationVariables)
        {
            throw Error("operator.resource.limit", "Calculation variable count exceeds the configured limit.");
        }

        if (parameters.Keys.Any(ExpressionParser.IsReservedName))
        {
            throw Error("operator.transform.calculate.variables", "Calculation parameter name is reserved.");
        }

        var parser = new ExpressionParser(expression, parameters.Keys.ToImmutableHashSet(StringComparer.Ordinal),
            Configuration, cancellationToken);
        var parsed = parser.Parse();
        var identifiers = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        var fanOut = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        var aggregate = ImmutableHashSet.CreateBuilder<string>(StringComparer.Ordinal);
        parsed.Collect(false, identifiers, fanOut, aggregate);
        var unused = parameters.Keys.Where(name => !identifiers.Contains(name)).ToArray();
        if (unused.Length > 0)
        {
            throw Error("operator.transform.calculate.invalid", $"Unused calculation parameter '{unused[0]}'.");
        }

        var mixed = fanOut.Intersect(aggregate).FirstOrDefault();
        if (mixed is not null)
        {
            throw Error("operator.transform.calculate.invalid",
                $"Calculation parameter '{mixed}' cannot be both expanded and aggregated.");
        }

        var decimals = OptionalIntegerInput(execution, "decimals");
        if (decimals.Match(() => false, value => value is < 0 or > 28))
        {
            throw Error("operator.transform.calculate.decimals", "Decimals must be a whole number from 0 to 28.");
        }

        var output = Text(execution, "output", "number").Value;
        if (output is not ("number" or "text"))
        {
            throw Error("operator.transform.calculate.output", "Output must be 'number' or 'text'.");
        }

        var invocations = new List<ImmutableDictionary<string, OperatorValue>> { parameters.ToImmutable() };
        var isList = false;
        foreach (var (name, value) in parameters.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!fanOut.Contains(name) || !TryListItems(value, cancellationToken, out var items))
            {
                continue;
            }

            isList = true;
            var expandedCount = (long)invocations.Count * items.Length;
            if (expandedCount > Configuration.MaximumListItems)
            {
                throw Error("operator.resource.limit", "Calculation expansion exceeds the configured output item limit.");
            }

            var expanded = new List<ImmutableDictionary<string, OperatorValue>>((int)expandedCount);
            foreach (var invocation in invocations)
            {
                foreach (var item in items)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    expanded.Add(invocation.SetItem(name, item));
                }
            }
            invocations = expanded;
        }

        var results = ImmutableArray.CreateBuilder<CalculationValue>(invocations.Count);
        foreach (var invocation in invocations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var context = new EvaluationContext(invocation, cancellationToken, Configuration);
                var result = parsed.Evaluate(context);
                if (result.Boolean.Match(() => true, _ => false) && decimals.Match(() => false, _ => true))
                {
                    result = new CalculationValue(decimal.Round(result.Number, decimals.GetOrElse(0), MidpointRounding.AwayFromZero));
                }

                results.Add(result);
            }
            catch (Exception exception) when (exception is ArithmeticException or ArgumentException or FormatException or InvalidOperationException)
            {
                throw Error("operator.transform.calculate.invalid", "The calculation could not be completed.");
            }
        }

        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(BuildOutput(results.ToImmutable(), output, isList, parsed.ResultType));
    }

    private Validation<ImmutableDictionary<string, OperatorValue>> BuildOutput(
        ImmutableArray<CalculationValue> values,
        string output,
        bool isList,
        CalculationResultType resultType)
    {
        if (isList && values.IsEmpty)
        {
            return output == "text"
                ? Output("texts", new OperatorTextList([]))
                : resultType switch
                {
                    CalculationResultType.Number => Output("numbers", new OperatorList([])),
                    CalculationResultType.Boolean => Output("booleans", new OperatorList([])),
                    _ => Output("items", new OperatorList([]))
                };
        }

        var converted = values.Select(value => output == "text"
            ? (OperatorValue)new OperatorText(value.ToString())
            : value.Boolean.Match(
                () => new OperatorNumber(value.Number),
                boolean => (OperatorValue)new OperatorBoolean(boolean))).ToImmutableArray();
        if (!isList)
        {
            var value = converted[0];
            return value switch
            {
                OperatorText text => Output("text", text),
                OperatorBoolean boolean => Output("boolean", boolean),
                OperatorNumber number => Output("result", number),
                _ => throw Error("operator.transform.calculate.output", "Calculation result type is not supported.")
            };
        }

        if (converted.All(value => value is OperatorText))
        {
            return Output("texts", new OperatorTextList(converted.Cast<OperatorText>().Select(value => value.Value).ToImmutableArray()));
        }

        if (converted.All(value => value is OperatorNumber))
        {
            return Output("numbers", new OperatorList(converted));
        }

        if (converted.All(value => value is OperatorBoolean))
        {
            return Output("booleans", new OperatorList(converted));
        }

        return Output("items", new OperatorList(converted));
    }

    private static bool TryListItems(OperatorValue value, CancellationToken cancellationToken,
        out ImmutableArray<OperatorValue> items)
    {
        if (value is OperatorTextList textList)
        {
            var converted = ImmutableArray.CreateBuilder<OperatorValue>(textList.Values.Length);
            foreach (var item in textList.Values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                converted.Add(new OperatorText(item));
            }
            items = converted.MoveToImmutable();
            return true;
        }

        if (value is OperatorList list)
        {
            items = list.Values;
            return true;
        }

        items = [];
        return false;
    }

    private Option<int> OptionalIntegerInput(OperatorNodeExecution execution, string name)
    {
        if (!execution.Inputs.TryGetValue(name, out var input))
        {
            return None;
        }

        if (input is not OperatorNumber number
            || number.Value != decimal.Truncate(number.Value)
            || number.Value is < int.MinValue or > int.MaxValue)
        {
            throw Error("operator.transform.calculate.decimals", $"Input '{name}' must be a whole 32-bit number.");
        }

        return Some((int)number.Value);
    }

    private readonly record struct CalculationValue(decimal Number, Option<bool> Boolean = default)
    {
        public decimal Numeric()
        {
            var number = Number;
            return Boolean.Match(
                () => number,
                _ => throw new InvalidOperationException("Arithmetic requires numeric operands."));
        }
        public bool Logical() => Boolean.Match(
            () => throw new InvalidOperationException("Logical operations require boolean operands."),
            value => value);
        public override string ToString()
        {
            var number = Number;
            return Boolean.Match(
                () => number.ToString(CultureInfo.InvariantCulture),
                value => value ? "true" : "false");
        }
        public static CalculationValue Bool(bool value) => new(0, Some(value));
    }

    private enum CalculationResultType
    {
        Unknown,
        Number,
        Boolean
    }

    private sealed class EvaluationContext(
        ImmutableDictionary<string, OperatorValue> parameters,
        CancellationToken cancellationToken,
        OperatorBuiltInNodeConfiguration configuration)
    {
        private int operations;

        public void Step()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (++operations > configuration.MaximumCalculationOperations)
            {
                throw new OperatorExecutionException("operator.resource.limit", "Calculation exceeds the configured operation limit.");
            }
        }

        public CalculationValue Read(string name)
        {
            Step();
            if (!parameters.TryGetValue(name, out var value))
            {
                throw new InvalidOperationException($"Calculation parameter '{name}' is missing.");
            }

            return value switch
            {
                OperatorNumber number => new CalculationValue(number.Value),
                OperatorBoolean boolean => new CalculationValue(boolean.Value ? 1 : 0),
                OperatorText text when decimal.TryParse(text.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) =>
                    new CalculationValue(number),
                _ => throw new InvalidOperationException($"Calculation parameter '{name}' must be numeric.")
            };
        }

        public CalculationValue Aggregate(string name, string operation)
        {
            Step();
            if (!parameters.TryGetValue(name, out var parameter))
            {
                throw new InvalidOperationException($"Calculation parameter '{name}' is missing.");
            }

            if (!TryListItems(parameter, cancellationToken, out var items))
            {
                items = [parameter];
            }
            if (items.Length > configuration.MaximumListItems)
            {
                throw new OperatorExecutionException("operator.resource.limit", "Aggregate input exceeds the configured item limit.");
            }

            if (operation == "count")
            {
                return new CalculationValue(items.Length);
            }

            var values = new decimal[items.Length];
            for (var index = 0; index < items.Length; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                values[index] = Convert(items[index], name).Numeric();
            }
            if (values.Length == 0)
            {
                if (operation == "sum")
                {
                    return new CalculationValue(0);
                }

                throw new InvalidOperationException($"Aggregate '{operation}' requires a non-empty list.");
            }

            return new CalculationValue(operation switch
            {
                "sum" => values.Sum(),
                "avg" => values.Average(),
                "minOf" => values.Min(),
                "maxOf" => values.Max(),
                "median" => Median(values),
                _ => throw new InvalidOperationException("Unsupported aggregate.")
            });
        }

        private static CalculationValue Convert(OperatorValue value, string name) => value switch
        {
            OperatorNumber number => new CalculationValue(number.Value),
            OperatorBoolean boolean => new CalculationValue(boolean.Value ? 1 : 0),
            OperatorText text when decimal.TryParse(text.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) =>
                new CalculationValue(number),
            _ => throw new InvalidOperationException($"Calculation parameter '{name}' must contain numeric values.")
        };

        private static decimal Median(decimal[] values)
        {
            Array.Sort(values);
            var middle = values.Length / 2;
            if (values.Length % 2 == 1)
            {
                return values[middle];
            }

            var lower = values[middle - 1];
            var upper = values[middle];
            return Math.Sign(lower) == Math.Sign(upper) ? lower + (upper - lower) / 2m : (lower + upper) / 2m;
        }
    }

    private abstract record ExpressionNode
    {
        public abstract CalculationValue Evaluate(EvaluationContext context);
        public virtual CalculationResultType ResultType => CalculationResultType.Unknown;
        public virtual void Collect(bool insideAggregate, ImmutableHashSet<string>.Builder identifiers,
            ImmutableHashSet<string>.Builder fanOut, ImmutableHashSet<string>.Builder aggregate)
        {
        }
    }

    private sealed record ConstantNode(CalculationValue Value) : ExpressionNode
    {
        public override CalculationResultType ResultType =>
            Value.Boolean.Match(() => CalculationResultType.Number, _ => CalculationResultType.Boolean);

        public override CalculationValue Evaluate(EvaluationContext context)
        {
            context.Step();
            return Value;
        }
    }

    private sealed record ParameterNode(string Name) : ExpressionNode
    {
        public override CalculationResultType ResultType => CalculationResultType.Number;
        public override CalculationValue Evaluate(EvaluationContext context) => context.Read(Name);
        public override void Collect(bool insideAggregate, ImmutableHashSet<string>.Builder identifiers,
            ImmutableHashSet<string>.Builder fanOut, ImmutableHashSet<string>.Builder aggregate)
        {
            identifiers.Add(Name);
            (insideAggregate ? aggregate : fanOut).Add(Name);
        }
    }

    private sealed record UnaryNode(string Operation, ExpressionNode Item) : ExpressionNode
    {
        public override CalculationResultType ResultType =>
            Operation == "!" ? CalculationResultType.Boolean : CalculationResultType.Number;

        public override CalculationValue Evaluate(EvaluationContext context)
        {
            context.Step();
            var value = Item.Evaluate(context);
            return Operation switch
            {
                "!" => CalculationValue.Bool(!value.Logical()),
                "+" => new CalculationValue(value.Numeric()),
                "-" => new CalculationValue(checked(-value.Numeric())),
                _ => throw new InvalidOperationException("Unsupported unary operator.")
            };
        }

        public override void Collect(bool insideAggregate, ImmutableHashSet<string>.Builder identifiers,
            ImmutableHashSet<string>.Builder fanOut, ImmutableHashSet<string>.Builder aggregate) =>
            Item.Collect(insideAggregate, identifiers, fanOut, aggregate);
    }

    private sealed record BinaryNode(string Operation, ExpressionNode Left, ExpressionNode Right) : ExpressionNode
    {
        public override CalculationResultType ResultType => Operation is "&&" or "||" or "==" or "!="
            or "<" or "<=" or ">" or ">="
                ? CalculationResultType.Boolean
                : CalculationResultType.Number;

        public override CalculationValue Evaluate(EvaluationContext context)
        {
            context.Step();
            var left = Left.Evaluate(context);
            if (Operation == "&&")
            {
                return CalculationValue.Bool(left.Logical() && Right.Evaluate(context).Logical());
            }

            if (Operation == "||")
            {
                return CalculationValue.Bool(left.Logical() || Right.Evaluate(context).Logical());
            }

            var right = Right.Evaluate(context);
            if (Operation is "==" or "!=")
            {
                var equal = left.Boolean.Match(() => false, _ => true)
                    || right.Boolean.Match(() => false, _ => true)
                    ? left.Boolean.Match(
                        () => false,
                        leftBoolean => right.Boolean.Match(
                            () => false,
                            rightBoolean => leftBoolean == rightBoolean))
                    : left.Number == right.Number;
                return CalculationValue.Bool(Operation == "==" ? equal : !equal);
            }

            var a = left.Numeric();
            var b = right.Numeric();
            return Operation switch
            {
                "+" => new CalculationValue(checked(a + b)),
                "-" => new CalculationValue(checked(a - b)),
                "*" => new CalculationValue(checked(a * b)),
                "/" when b != 0 => new CalculationValue(a / b),
                "%" when b != 0 => new CalculationValue(a % b),
                "/" or "%" => throw new InvalidOperationException("Division by zero."),
                "^" => new CalculationValue(Power(a, b)),
                "<" => CalculationValue.Bool(a < b),
                "<=" => CalculationValue.Bool(a <= b),
                ">" => CalculationValue.Bool(a > b),
                ">=" => CalculationValue.Bool(a >= b),
                _ => throw new InvalidOperationException("Unsupported calculation operator.")
            };
        }

        public override void Collect(bool insideAggregate, ImmutableHashSet<string>.Builder identifiers,
            ImmutableHashSet<string>.Builder fanOut, ImmutableHashSet<string>.Builder aggregate)
        {
            Left.Collect(insideAggregate, identifiers, fanOut, aggregate);
            Right.Collect(insideAggregate, identifiers, fanOut, aggregate);
        }
    }

    private sealed record ConditionalNode(ExpressionNode Condition, ExpressionNode WhenTrue, ExpressionNode WhenFalse) : ExpressionNode
    {
        public override CalculationResultType ResultType =>
            WhenTrue.ResultType == WhenFalse.ResultType ? WhenTrue.ResultType : CalculationResultType.Unknown;

        public override CalculationValue Evaluate(EvaluationContext context)
        {
            context.Step();
            return Condition.Evaluate(context).Logical()
                ? WhenTrue.Evaluate(context)
                : WhenFalse.Evaluate(context);
        }

        public override void Collect(bool insideAggregate, ImmutableHashSet<string>.Builder identifiers,
            ImmutableHashSet<string>.Builder fanOut, ImmutableHashSet<string>.Builder aggregate)
        {
            Condition.Collect(insideAggregate, identifiers, fanOut, aggregate);
            WhenTrue.Collect(insideAggregate, identifiers, fanOut, aggregate);
            WhenFalse.Collect(insideAggregate, identifiers, fanOut, aggregate);
        }
    }

    private sealed record FunctionNode(string Name, ImmutableArray<ExpressionNode> Arguments) : ExpressionNode
    {
        public override CalculationResultType ResultType => Name == "if"
            ? Arguments[1].ResultType == Arguments[2].ResultType
                ? Arguments[1].ResultType
                : CalculationResultType.Unknown
            : CalculationResultType.Number;

        public override CalculationValue Evaluate(EvaluationContext context)
        {
            context.Step();
            if (Name == "if")
            {
                return Arguments[0].Evaluate(context).Logical()
                    ? Arguments[1].Evaluate(context)
                    : Arguments[2].Evaluate(context);
            }

            if (Name is "sum" or "avg" or "count" or "minOf" or "maxOf" or "median")
            {
                return context.Aggregate(((ParameterNode)Arguments[0]).Name, Name);
            }

            var values = Arguments.Select(argument => argument.Evaluate(context).Numeric()).ToArray();
            var x = values[0];
            return new CalculationValue(Name switch
            {
                "abs" => Math.Abs(x),
                "sign" => Math.Sign(x),
                "round" => Math.Round(x, values.Length == 1 ? 0 : Integer(values[1]), MidpointRounding.AwayFromZero),
                "floor" => Math.Floor(x),
                "ceil" => Math.Ceiling(x),
                "trunc" => Math.Truncate(x),
                "min" => values.Min(),
                "max" => values.Max(),
                "clamp" => Math.Clamp(x, values[1], values[2]),
                "sqrt" => checked((decimal)Math.Sqrt((double)x)),
                "pow" => Power(x, values[1]),
                "exp" => checked((decimal)Math.Exp((double)x)),
                "ln" => checked((decimal)Math.Log((double)x)),
                "log10" => checked((decimal)Math.Log10((double)x)),
                "log" => checked((decimal)Math.Log((double)x, (double)values[1])),
                _ => throw new InvalidOperationException("Unsupported calculation function.")
            });
        }

        public override void Collect(bool insideAggregate, ImmutableHashSet<string>.Builder identifiers,
            ImmutableHashSet<string>.Builder fanOut, ImmutableHashSet<string>.Builder aggregate)
        {
            var isAggregate = Name is "sum" or "avg" or "count" or "minOf" or "maxOf" or "median";
            foreach (var argument in Arguments)
            {
                argument.Collect(insideAggregate || isAggregate, identifiers, fanOut, aggregate);
            }
        }

        private static int Integer(decimal value) =>
            value >= 0 && value <= 28 && decimal.Truncate(value) == value
                ? (int)value
                : throw new InvalidOperationException("round precision must be a whole number from 0 to 28.");
    }

    private static decimal Power(decimal value, decimal exponent)
    {
        if (decimal.Truncate(exponent) != exponent || exponent is < int.MinValue or > int.MaxValue)
        {
            return checked((decimal)Math.Pow((double)value, (double)exponent));
        }

        var negative = exponent < 0;
        var remaining = (long)Math.Abs(exponent);
        var result = 1m;
        while (remaining > 0)
        {
            if ((remaining & 1) != 0)
            {
                result = checked(result * value);
            }

            remaining >>= 1;
            if (remaining > 0)
            {
                value = checked(value * value);
            }
        }

        return negative ? 1m / result : result;
    }

    private sealed class ExpressionParser(
        string expression,
        ImmutableHashSet<string> parameters,
        OperatorBuiltInNodeConfiguration configuration,
        CancellationToken cancellationToken)
    {
        private static readonly ImmutableDictionary<string, (int Min, int Max)> Functions =
            new Dictionary<string, (int, int)>(StringComparer.Ordinal)
            {
                ["abs"] = (1, 1), ["sign"] = (1, 1), ["round"] = (1, 2), ["floor"] = (1, 1),
                ["ceil"] = (1, 1), ["trunc"] = (1, 1), ["min"] = (2, 500), ["max"] = (2, 500),
                ["clamp"] = (3, 3), ["sqrt"] = (1, 1), ["pow"] = (2, 2), ["exp"] = (1, 1),
                ["ln"] = (1, 1), ["log10"] = (1, 1), ["log"] = (2, 2), ["if"] = (3, 3),
                ["sum"] = (1, 1), ["avg"] = (1, 1), ["count"] = (1, 1), ["minOf"] = (1, 1),
                ["maxOf"] = (1, 1), ["median"] = (1, 1)
            }.ToImmutableDictionary(StringComparer.Ordinal);
        private int position;
        private int nodes;

        public static bool IsReservedName(string name) =>
            Functions.ContainsKey(name) || name is "true" or "false";

        public ExpressionNode Parse()
        {
            var result = ParseExpression(0, 0);
            WhiteSpace();
            if (position != expression.Length)
            {
                Fail("Unexpected trailing input.");
            }

            return result;
        }

        private ExpressionNode ParseExpression(int minimum, int depth)
        {
            Guard(depth);
            var left = ParsePrimary(depth);
            while (true)
            {
                WhiteSpace();
                var operation = ReadOperator();
                var precedence = operation switch
                {
                    "||" => 1,
                    "&&" => 2,
                    "==" or "!=" => 3,
                    "<" or "<=" or ">" or ">=" => 4,
                    "+" or "-" => 5,
                    "*" or "/" or "%" => 6,
                    "^" => 7,
                    _ => -1
                };
                if (precedence < minimum)
                {
                    break;
                }

                position += operation.Length;
                var right = ParseExpression(operation == "^" ? precedence : precedence + 1, depth + 1);
                left = Add(new BinaryNode(operation, left, right));
            }

            if (minimum == 0 && Take("?"))
            {
                var whenTrue = ParseExpression(0, depth + 1);
                Require(":");
                left = Add(new ConditionalNode(left, whenTrue, ParseExpression(0, depth + 1)));
            }

            return left;
        }

        private ExpressionNode ParsePrimary(int depth)
        {
            Guard(depth);
            WhiteSpace();
            if (Take("!"))
            {
                return Add(new UnaryNode("!", ParsePrimary(depth + 1)));
            }

            if (Take("-"))
            {
                return Add(new UnaryNode("-", ParsePrimary(depth + 1)));
            }

            if (Take("+"))
            {
                return Add(new UnaryNode("+", ParsePrimary(depth + 1)));
            }

            if (Take("("))
            {
                var inner = ParseExpression(0, depth + 1);
                Require(")");
                return inner;
            }

            if (position < expression.Length && (char.IsAsciiDigit(expression[position]) || expression[position] == '.'))
            {
                var start = position;
                while (position < expression.Length && char.IsAsciiDigit(expression[position]))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    position++;
                }

                if (position < expression.Length && expression[position] == '.')
                {
                    position++;
                    while (position < expression.Length && char.IsAsciiDigit(expression[position]))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        position++;
                    }
                }

                if (position < expression.Length && expression[position] is 'e' or 'E')
                {
                    position++;
                    if (position < expression.Length && expression[position] is '+' or '-')
                    {
                        position++;
                    }

                    while (position < expression.Length && char.IsAsciiDigit(expression[position]))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        position++;
                    }
                }

                if (!decimal.TryParse(expression.AsSpan(start, position - start), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out var number))
                {
                    Fail("Invalid decimal number.");
                }

                return Add(new ConstantNode(new CalculationValue(number)));
            }

            if (position < expression.Length && (char.IsAsciiLetter(expression[position]) || expression[position] == '_'))
            {
                var start = position++;
                while (position < expression.Length && (char.IsAsciiLetterOrDigit(expression[position]) || expression[position] == '_'))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    position++;
                }

                var name = expression[start..position];
                if (name is "true" or "false")
                {
                    return Add(new ConstantNode(CalculationValue.Bool(name == "true")));
                }

                if (Take("("))
                {
                    if (!Functions.TryGetValue(name, out var arity))
                    {
                        Fail("Unknown calculation function.");
                    }

                    var arguments = ImmutableArray.CreateBuilder<ExpressionNode>();
                    if (!Take(")"))
                    {
                        do
                        {
                            arguments.Add(ParseExpression(0, depth + 1));
                        }
                        while (Take(","));
                        Require(")");
                    }

                    if (arguments.Count < arity.Min || arguments.Count > arity.Max)
                    {
                        Fail("Wrong calculation function argument count.");
                    }

                    if (name is "sum" or "avg" or "count" or "minOf" or "maxOf" or "median"
                        && arguments[0] is not ParameterNode)
                    {
                        Fail("Aggregate functions require a parameter name.");
                    }

                    return Add(new FunctionNode(name, arguments.ToImmutable()));
                }

                if (!parameters.Contains(name))
                {
                    Fail($"Calculation parameter '{name}' is not declared.");
                }

                return Add(new ParameterNode(name));
            }

            Fail("Expected a number, boolean, parameter, or parenthesized expression.");
            return new ConstantNode(default);
        }

        private ExpressionNode Add(ExpressionNode node)
        {
            if (++nodes > configuration.MaximumCalculationNodes)
            {
                throw new OperatorExecutionException("operator.resource.limit", "Calculation expression exceeds the configured node limit.");
            }

            return node;
        }

        private void Guard(int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (depth > configuration.MaximumCalculationNesting)
            {
                throw new OperatorExecutionException("operator.resource.limit", "Calculation nesting exceeds the configured limit.");
            }
        }

        private string ReadOperator()
        {
            foreach (var operation in new[] { "||", "&&", "==", "!=", "<=", ">=", "+", "-", "*", "/", "%", "^", "<", ">" })
            {
                if (expression.AsSpan(position).StartsWith(operation, StringComparison.Ordinal))
                {
                    return operation;
                }
            }

            return "";
        }

        private bool Take(string token)
        {
            WhiteSpace();
            if (!expression.AsSpan(position).StartsWith(token, StringComparison.Ordinal))
            {
                return false;
            }

            position += token.Length;
            return true;
        }

        private void Require(string token)
        {
            if (!Take(token))
            {
                Fail($"Expected '{token}'.");
            }
        }

        private void WhiteSpace()
        {
            while (position < expression.Length && char.IsWhiteSpace(expression[position]))
            {
                cancellationToken.ThrowIfCancellationRequested();
                position++;
            }
        }

        private static void Fail(string message) =>
            throw new OperatorExecutionException("operator.transform.calculate.invalid", message);
    }
}
