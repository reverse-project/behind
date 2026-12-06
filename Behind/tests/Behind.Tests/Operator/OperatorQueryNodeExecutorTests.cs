using System.Collections.Immutable;
using Behind.Common;
using Behind.Operator.Common;
using Behind.Operator.Domain;
using Microsoft.Extensions.DependencyInjection;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorQueryNodeExecutorTests
{
    [Fact]
    public async Task Query_ExecutesOnlyAnAllowlistedNamedIntegrationOperation()
    {
        var records = new OperatorList([
            new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("id", new OperatorText("record-1")))
        ]);
        var integration = new Integration("http-catalog", ["catalog.items"], records);
        var executor = new OperatorQueryNodeExecutor([integration]);
        var context = new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "trace-1", DateTimeOffset.UtcNow);
        var execution = Execution(executor,
            ("integration", new OperatorText("http-catalog")),
            ("operation", new OperatorText("catalog.items")),
            ("parameters", new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty
                .Add("limit", new OperatorNumber(5)))),
            context);

        var result = await executor.ExecuteAsync(execution, CancellationToken.None);

        Assert.True(result.IsValid);
        Assert.Equal(records, result.Match(_ => throw new InvalidOperationException(), value => (OperatorList)value["records"]));
        var request = integration.Request.Match(
            () => throw new InvalidOperationException(), value => value);
        Assert.Equal(context, request.Context);
        Assert.Equal(execution.IdempotencyKey, request.IdempotencyKey);
        Assert.Equal(new OperatorNumber(5), request.Parameters.Values["limit"]);
        Assert.Equal("catalog.items", request.OperationKey);
    }

    [Fact]
    public async Task Query_RejectsUnknownIntegrationOrNonAllowlistedOperationWithoutCallingProvider()
    {
        var integration = new Integration("http-catalog", ["catalog.items"],
            new OperatorList([]));
        var executor = new OperatorQueryNodeExecutor([integration]);

        var unknown = await executor.ExecuteAsync(Execution(executor,
            ("integration", new OperatorText("unregistered")),
            ("operation", new OperatorText("catalog.items")),
            ("parameters", new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty))), CancellationToken.None);
        var blocked = await executor.ExecuteAsync(Execution(executor,
            ("integration", new OperatorText("http-catalog")),
            ("operation", new OperatorText("catalog.delete")),
            ("parameters", new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty))), CancellationToken.None);

        Assert.False(unknown.IsValid);
        Assert.False(blocked.IsValid);
        Assert.True(integration.Request.IsNone());
        Assert.Equal("Operator.Read", Assert.Single(executor.Capability.RequiredPermissions));
    }

    [Fact]
    public async Task Query_RejectsInvalidRowsAndPropagatesCancellation()
    {
        var integration = new Integration("ai-agent", ["extract.records"], new OperatorText("not a record list"));
        var executor = new OperatorQueryNodeExecutor([integration]);
        var execution = Execution(executor,
            ("integration", new OperatorText("ai-agent")),
            ("operation", new OperatorText("extract.records")),
            ("parameters", new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty)));

        var invalid = await executor.ExecuteAsync(execution, CancellationToken.None);
        Assert.False(invalid.IsValid);

        using var cancellation = new CancellationTokenSource();
        integration.Cancel = true;
        integration.CancellationSource = cancellation;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
            await executor.ExecuteAsync(execution, cancellation.Token));
    }

    [Fact]
    public async Task Query_PreservesExpectedIntegrationExecutionErrors()
    {
        var integration = new Integration("http-catalog", ["catalog.items"],
            new OperatorList([]))
        {
            Failure = new OperatorExecutionException("catalog.denied", "Provider denied this operation.")
        };
        var executor = new OperatorQueryNodeExecutor([integration]);
        var execution = Execution(executor,
            ("integration", new OperatorText("http-catalog")),
            ("operation", new OperatorText("catalog.items")),
            ("parameters", new OperatorObject(ImmutableDictionary<string, OperatorValue>.Empty)));

        var error = await Assert.ThrowsAsync<OperatorExecutionException>(async () =>
            await executor.ExecuteAsync(execution, CancellationToken.None));

        Assert.Equal("catalog.denied", error.Code);
    }

    [Fact]
    public void Registration_AddsAllFourBuiltInExecutorsAndAcceptsHostOptions()
    {
        var options = new OperatorClassificationExecutionOptions(TimeSpan.FromSeconds(2));
        using var provider = new ServiceCollection()
            .AddOperatorQueryAndClassificationExecutors(options)
            .BuildServiceProvider();
        var executors = provider.GetServices<IOperatorNodeExecutor>().ToArray();

        Assert.Equal(4, executors.Length);
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.query.integration");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.classification.mapping");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.classification.rule");
        Assert.Contains(executors, executor => executor.Capability.Reference.Key == "operator.classification.ignore");
        Assert.Same(options, provider.GetRequiredService<OperatorClassificationExecutionOptions>());
        Assert.IsType<OperatorClassificationRuleExecutor>(executors.Single(executor =>
            executor.Capability.Reference.Key == "operator.classification.rule"));
    }

    private static OperatorNodeExecution Execution(
        IOperatorNodeExecutor executor,
        (string Name, OperatorValue Value) first,
        (string Name, OperatorValue Value) second,
        (string Name, OperatorValue Value) third,
        Option<OperatorRunContext> context = default) =>
        new(new OperatorNodeAddress([], Guid.NewGuid()),
            new OperatorExecutionNode(Guid.NewGuid(), "query", executor.Capability.Reference),
            context.Match(
                () => new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "query-test", DateTimeOffset.UtcNow),
                value => value),
            ImmutableDictionary<string, OperatorValue>.Empty
                .Add(first.Name, first.Value).Add(second.Name, second.Value).Add(third.Name, third.Value),
            "idempotency-test");

    private sealed class Integration(
        string integrationKey,
        IEnumerable<string> allowedOperations,
        OperatorValue result) : IOperatorIntegration
    {
        private readonly HashSet<string> _allowedOperations = allowedOperations.ToHashSet(StringComparer.Ordinal);

        public string IntegrationKey { get; } = integrationKey;
        public Option<OperatorIntegrationRequest> Request { get; private set; } = None;
        public Option<CancellationTokenSource> CancellationSource { get; set; } = None;
        public Option<OperatorExecutionException> Failure { get; set; } = None;
        public bool Cancel { get; set; }

        public bool SupportsReadOnlyOperation(string operationKey) => _allowedOperations.Contains(operationKey);

        public ValueTask<Validation<OperatorValue>> ExecuteAsync(
            OperatorIntegrationRequest request,
            CancellationToken cancellationToken)
        {
            Request = Some(request);
            if (Cancel)
            {
                CancellationSource.ForEach(source => source.Cancel());
                cancellationToken.ThrowIfCancellationRequested();
            }

            return Failure.Match(
                () => new ValueTask<Validation<OperatorValue>>(Valid(result)),
                error => throw error);
        }
    }
}
