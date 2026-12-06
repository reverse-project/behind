using System.Collections.Immutable;
using System.Text;
using Behind.Common;

namespace Behind.Operator.Common;

public static class OperatorTabularNodeExecutors
{
    public static ImmutableArray<IOperatorNodeExecutor> CreateAll(
        OperatorBuiltInNodeConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        configuration.Validate();
        ImmutableArray<IOperatorNodeExecutor> executors =
        [
            new DelimitedTabularExecutor("csv", ',', configuration),
            new DelimitedTabularExecutor("tsv", '\t', configuration),
            new FixedLengthTabularExecutor(configuration)
        ];
        return executors.AddRange(executors.Select(executor => new ExecutionStageNodeExecutor(executor)));
    }
}

internal abstract class TabularExecutor(
    string format,
    ImmutableArray<OperatorPort> inputs,
    OperatorBuiltInNodeConfiguration configuration) : BuiltInExecutor(
        $"operator.transform.parse-{format}", $"operator.transform.parse-{format}",
        OperatorNodeKind.Transformer, OperatorStage.DataCollection,
        inputs, OperatorDataType.List, configuration, OperatorRetrySafety.Idempotent)
{
    protected ImmutableArray<string> Columns(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        if (!execution.Inputs.TryGetValue("columns", out var value))
        {
            return [];
        }

        if (value is not OperatorTextList columns || columns.Values.IsDefaultOrEmpty)
        {
            throw Error("operator.tabular.columns", "Columns must be a nonempty text list.");
        }

        ValidateColumns(columns.Values, cancellationToken);
        return columns.Values;
    }

    protected void ValidateColumns(ImmutableArray<string> columns, CancellationToken cancellationToken)
    {
        if (columns.Length > Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "Columns exceed the configured item limit.");
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        long characters = 0;
        foreach (var column in columns)
        {
            CheckCancellation(cancellationToken);
            if (string.IsNullOrWhiteSpace(column) || !names.Add(column))
            {
                throw Error("operator.tabular.columns", "Column names must be nonblank and unique.");
            }

            characters += column.Length;
            if (characters > Configuration.MaximumTextCharacters)
            {
                throw Error("operator.resource.limit", "Column names exceed the configured character limit.");
            }
        }
    }

    protected sealed class Rows(
        OperatorBuiltInNodeConfiguration configuration,
        ImmutableArray<string> columns,
        bool header,
        Action<ImmutableArray<string>> validateColumns,
        CancellationToken cancellationToken)
    {
        private readonly ImmutableArray<OperatorValue>.Builder _rows = ImmutableArray.CreateBuilder<OperatorValue>();
        private ImmutableArray<string> _columns = columns;
        private int _columnCount = columns.Length;
        private bool _header = header;
        private long _cells;

        public void Add(ImmutableArray<string> fields)
        {
            CheckCancellation(cancellationToken);
            _cells += fields.Length;
            if (_cells > configuration.MaximumListItems || _rows.Count >= configuration.MaximumListItems)
            {
                throw Error("operator.resource.limit", "Parsed rows or cells exceed the configured item limit.");
            }

            if (_header)
            {
                validateColumns(fields);
                _columns = fields;
                _columnCount = fields.Length;
                _header = false;
                return;
            }

            if (_columnCount == 0)
            {
                _columnCount = fields.Length;
            }

            if (fields.Length != _columnCount)
            {
                throw Error("operator.tabular.row", "Every row must have the expected number of columns.");
            }

            if (_columns.IsEmpty)
            {
                var values = ImmutableArray.CreateBuilder<OperatorValue>(fields.Length);
                foreach (var field in fields)
                {
                    CheckCancellation(cancellationToken);
                    values.Add(new OperatorText(field));
                }

                _rows.Add(new OperatorList(values.ToImmutable()));
            }
            else
            {
                var values = ImmutableDictionary.CreateBuilder<string, OperatorValue>(StringComparer.Ordinal);
                for (var index = 0; index < fields.Length; index++)
                {
                    CheckCancellation(cancellationToken);
                    values.Add(_columns[index], new OperatorText(fields[index]));
                }

                _rows.Add(new OperatorObject(values.ToImmutable()));
            }
        }

        public OperatorList Result() => new(_rows.ToImmutable());

        public bool HeaderPending => _header;
    }
}

internal sealed class DelimitedTabularExecutor(
    string format,
    char delimiter,
    OperatorBuiltInNodeConfiguration configuration) : TabularExecutor(
        format,
        [
            Input("value", OperatorDataType.Text),
            Input("columns", OperatorDataType.TextList, false),
            Input("header", OperatorDataType.Boolean, false)
        ],
        configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var text = Text(execution, "value").Value;
        CheckTextLength(text);
        var columns = Columns(execution, cancellationToken);
        var header = false;
        if (execution.Inputs.TryGetValue("header", out var value))
        {
            if (value is not OperatorBoolean flag)
            {
                throw Error("operator.input.invalid", "Input 'header' must be a boolean.");
            }

            header = flag.Value;
        }

        if (header && !columns.IsEmpty)
        {
            throw Error("operator.tabular.columns", "Use either a header row or explicit columns, not both.");
        }

        var rows = new Rows(Configuration, columns, header,
            names => ValidateColumns(names, cancellationToken), cancellationToken);
        var fields = ImmutableArray.CreateBuilder<string>();
        var field = new StringBuilder();
        var quoted = false;
        var closedQuote = false;
        var rowStarted = false;
        var start = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;

        void AddField()
        {
            if (fields.Count >= Configuration.MaximumListItems)
            {
                throw Error("operator.resource.limit", "A row exceeds the configured column limit.");
            }

            fields.Add(field.ToString());
            field.Clear();
            closedQuote = false;
        }

        for (var index = start; index < text.Length; index++)
        {
            CheckCancellation(cancellationToken);
            var character = text[index];
            rowStarted = true;
            if (quoted)
            {
                if (character == '"')
                {
                    if (index + 1 < text.Length && text[index + 1] == '"')
                    {
                        field.Append('"');
                        index++;
                    }
                    else
                    {
                        quoted = false;
                        closedQuote = true;
                    }
                }
                else
                {
                    field.Append(character);
                }

                continue;
            }

            if (character == delimiter)
            {
                AddField();
            }
            else if (character is '\r' or '\n')
            {
                AddField();
                rows.Add(fields.ToImmutable());
                fields.Clear();
                rowStarted = false;
                if (character == '\r' && index + 1 < text.Length && text[index + 1] == '\n')
                {
                    index++;
                }
            }
            else if (closedQuote)
            {
                throw Error("operator.tabular.quote", "Only a delimiter or record ending may follow a closing quote.");
            }
            else if (character == '"')
            {
                if (field.Length != 0)
                {
                    throw Error("operator.tabular.quote", "A quote may only appear at the start of a field.");
                }

                quoted = true;
            }
            else
            {
                field.Append(character);
            }
        }

        if (quoted)
        {
            throw Error("operator.tabular.quote", "A quoted field is not terminated.");
        }

        if (rowStarted)
        {
            AddField();
            rows.Add(fields.ToImmutable());
        }

        if (rows.HeaderPending)
        {
            throw Error("operator.tabular.columns", "A header row is required.");
        }

        CheckCancellation(cancellationToken);
        return ValueTask.FromResult(Output(rows.Result()));
    }
}

internal sealed class FixedLengthTabularExecutor(OperatorBuiltInNodeConfiguration configuration) : TabularExecutor(
    "fixed-length",
    [
        Input("value", OperatorDataType.Text),
        Input("widths", OperatorDataType.List),
        Input("columns", OperatorDataType.TextList, false)
    ],
    configuration)
{
    public override ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
        OperatorNodeExecution execution, CancellationToken cancellationToken)
    {
        CheckCancellation(cancellationToken);
        var text = Text(execution, "value").Value;
        CheckTextLength(text);
        if (!execution.Inputs.TryGetValue("widths", out var input)
            || input is not OperatorList widths
            || widths.Values.IsDefaultOrEmpty)
        {
            throw Error("operator.tabular.widths", "Widths must be a nonempty list of positive integer numbers.");
        }

        if (widths.Values.Length > Configuration.MaximumListItems)
        {
            throw Error("operator.resource.limit", "Widths exceed the configured item limit.");
        }

        var lengths = ImmutableArray.CreateBuilder<int>();
        long total = 0;
        foreach (var width in widths.Values)
        {
            CheckCancellation(cancellationToken);
            if (width is not OperatorNumber number
                || number.Value < 1
                || number.Value != decimal.Truncate(number.Value)
                || number.Value > Configuration.MaximumTextCharacters)
            {
                throw Error("operator.tabular.widths", "Each width must be a positive integer within the configured character limit.");
            }

            total += (int)number.Value;
            if (total > Configuration.MaximumTextCharacters)
            {
                throw Error("operator.resource.limit", "The record width exceeds the configured character limit.");
            }

            lengths.Add((int)number.Value);
        }

        var columns = Columns(execution, cancellationToken);
        if (!columns.IsEmpty && columns.Length != lengths.Count)
        {
            throw Error("operator.tabular.columns", "The column names and widths must have the same count.");
        }

        var rows = new Rows(Configuration, columns, false,
            names => ValidateColumns(names, cancellationToken), cancellationToken);
        var start = 0;
        for (var index = 0; index <= text.Length; index++)
        {
            CheckCancellation(cancellationToken);
            if (index < text.Length && text[index] is not ('\r' or '\n'))
            {
                continue;
            }

            if (index == text.Length && start == index)
            {
                break;
            }

            if (index - start != total)
            {
                throw Error("operator.tabular.row", "Each fixed-length record must exactly match the sum of its widths.");
            }

            var fields = ImmutableArray.CreateBuilder<string>(lengths.Count);
            var offset = start;
            foreach (var length in lengths)
            {
                CheckCancellation(cancellationToken);
                var end = offset + length;
                if (end < index && char.IsHighSurrogate(text[end - 1]) && char.IsLowSurrogate(text[end]))
                {
                    throw Error("operator.tabular.widths", "A field boundary cannot split a surrogate pair.");
                }

                fields.Add(text.Substring(offset, length));
                offset += length;
            }

            rows.Add(fields.ToImmutable());
            if (index < text.Length && text[index] == '\r'
                && index + 1 < text.Length && text[index + 1] == '\n')
            {
                index++;
            }

            start = index + 1;
        }

        CheckCancellation(cancellationToken);
        return ValueTask.FromResult(Output(rows.Result()));
    }
}
