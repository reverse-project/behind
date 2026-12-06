using System.Collections.Immutable;
using Behind.Common;
using Behind.Operator.Common;
using Microsoft.Extensions.Logging;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Domain;

public sealed class OperatorExecutionEngine
{
    private readonly ImmutableDictionary<OperatorCapabilityReference, IOperatorNodeExecutor> _executors;
    private readonly IOperatorExecutionAuthorization _authorization;
    private readonly ILogger<OperatorExecutionEngine> _logger;

    public OperatorExecutionEngine(
        IEnumerable<IOperatorNodeExecutor> executors,
        IOperatorExecutionAuthorization authorization,
        ILogger<OperatorExecutionEngine> logger)
    {
        _executors = executors.ToImmutableDictionary(executor => executor.Capability.Reference);
        _authorization = authorization;
        _logger = logger;
    }

    private sealed class Scope(OperatorScopeBindings bindings, OperatorRun run)
    {
        public OperatorScopeBindings Bindings { get; } = bindings;
        public OperatorRun Run { get; set; } = run;
        public bool HadFailure { get; set; }
        public ImmutableDictionary<string, OperatorValue> Outputs { get; set; } = ImmutableDictionary<string, OperatorValue>.Empty;
    }

    public async ValueTask<Validation<OperatorExecutionResult>> ExecuteAsync(
        VersionedKey<Guid> runId,
        OperatorGraph graph,
        IEnumerable<OperatorGraph> childGraphs,
        OperatorRunContext context,
        ImmutableDictionary<string, OperatorValue> inputs,
        OperatorHost host,
        CancellationToken cancellationToken = default,
        ImmutableArray<VersionedKey<Guid>> entityRevisions = default)
    {
        var started = OperatorRun.Start(runId, graph, context);
        if (!started.IsValid)
        {
            return started.Match(errors => Invalid<OperatorExecutionResult>(errors), _ => throw new InvalidOperationException());
        }

        var rootRun = Require(started) with
        {
            EntityRevisions = entityRevisions.IsDefault ? [] : entityRevisions,
            Inputs = inputs
        };
        var resolution = graph.Resolve(_executors.Values.Select(executor => executor.Capability), host, childGraphs);
        if (!resolution.IsValid)
        {
            var reason = resolution.Match(errors => string.Join("; ", errors), _ => string.Empty);
            var failed = Require(rootRun.Terminate(OperatorRunStatus.Failed, new OperatorDiagnostic("operator.resolution.failed", reason, None)));
            _logger.LogWarning("Operator run {RunId} failed resolution", runId);
            return new OperatorExecutionResult(new OperatorScopeExecution([], failed, ImmutableDictionary<string, OperatorValue>.Empty), []);
        }

        var plan = Require(resolution);
        if (inputs.Any(input => !graph.Inputs.Any(port => port.Name == input.Key)
                || !OperatorGraphValidationExtensions.IsValidValue(input.Value)
                || graph.Inputs.Single(port => port.Name == input.Key).Type != input.Value.Type)
            || graph.Inputs.Any(port => port.Required && !inputs.ContainsKey(port.Name)))
        {
            var failed = Require(rootRun.Terminate(OperatorRunStatus.Failed,
                new OperatorDiagnostic("operator.inputs.invalid", "Missing, unknown, or incompatible graph inputs.", None)));
            _logger.LogWarning("Operator run {RunId} has invalid graph inputs", runId);
            return new OperatorExecutionResult(new OperatorScopeExecution([], failed, ImmutableDictionary<string, OperatorValue>.Empty), []);
        }

        var scopes = plan.Scopes.ToDictionary(binding => PathKey(binding.InvocationPath), binding =>
            new Scope(binding, binding.InvocationPath.IsEmpty ? rootRun
                : Require(OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid()), binding.Plan.Graph, rootRun.Context))
                    with
                    {
                        EntityRevisions = rootRun.EntityRevisions,
                        Scope = new OperatorRunScope(rootRun.Id.Key, binding.InvocationPath)
                    }));
        var nodes = plan.Scopes.SelectMany(binding => binding.Plan.Nodes.Select(node =>
                (Address: new OperatorNodeAddress(binding.InvocationPath, node.Node.Id), Node: node)))
            .ToDictionary(entry => entry.Address, entry => entry.Node);
        var bindings = plan.Bindings.ToDictionary(binding => binding.Address);
        var outcomes = new Dictionary<OperatorNodeAddress, OperatorNodeOutcome>();
        var root = scopes[string.Empty];

        Option<OperatorValue> Read(OperatorValueSource source) => source switch
        {
            OperatorConstantSource constant => constant.Value,
            OperatorParameterSource parameter when inputs.TryGetValue(parameter.Port, out var value) => value,
            OperatorOutputSource output when !Blocked(scopes[PathKey(output.Address.InvocationPath)])
                && outcomes.TryGetValue(output.Address, out var outcome) && outcome.Status == OperatorNodeStatus.Succeeded
                && outcome.Outputs.TryGetValue(output.Port, out var value) => value,
            _ => None
        };

        bool Blocked(Scope scope) =>
            scope.Run.Status is OperatorRunStatus.Failed or OperatorRunStatus.Cancelled
            || Enumerable.Range(0, scope.Bindings.InvocationPath.Length).Any(length =>
                scopes[PathKey(scope.Bindings.InvocationPath.Take(length))].Run.Status is OperatorRunStatus.Failed or OperatorRunStatus.Cancelled);

        void GraphError(Scope scope, OperatorDiagnostic diagnostic)
        {
            if (scope.Bindings.Plan.Graph.ErrorPolicy == OperatorErrorPolicy.Stop)
            {
                Fail(scope, diagnostic);
            }
            else
            {
                scope.HadFailure = true;
                scope.Run = scope.Run with { Diagnostic = diagnostic };
                _logger.LogWarning("Operator run {RunId} continued after {Code}", scope.Run.Id, diagnostic.Code);
            }
        }

        void Fail(Scope scope, OperatorDiagnostic diagnostic)
        {
            if (scope.Run.Status == OperatorRunStatus.Running)
            {
                scope.Run = Require(scope.Run.Terminate(OperatorRunStatus.Failed, diagnostic));
            }

            _logger.LogWarning("Operator run {RunId} failed with {Code}", scope.Run.Id, diagnostic.Code);
            scope.Bindings.Invocation.ForEach(invocation =>
            {
                var parent = scopes[PathKey(scope.Bindings.InvocationPath.Take(scope.Bindings.InvocationPath.Length - 1))];
                if (invocation.EffectiveErrorPolicy(parent.Bindings.Plan.Graph.ErrorPolicy) == OperatorErrorPolicy.Stop)
                {
                    Fail(parent, new OperatorDiagnostic("operator.subgraph.failed", diagnostic.Reason, invocation.Id));
                }
                else
                {
                    parent.HadFailure = true;
                }
            });
        }

        try
        {
            foreach (var node in nodes.Values)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (_executors[node.Capability.Reference] is IOperatorNodeExecutorAvailability { IsAvailable: false })
                {
                    Fail(root, new OperatorDiagnostic("operator.capability.unavailable",
                        "The node executor is unavailable.", node.Node.Id));
                    break;
                }
                var access = await _authorization.ValidateAsync(node.Capability, rootRun.Context, cancellationToken);
                if (!access.IsValid)
                {
                    Fail(root, new OperatorDiagnostic("operator.authorization.denied",
                        access.Match(errors => string.Join("; ", errors), _ => string.Empty), node.Node.Id));
                    break;
                }
            }

            foreach (var stage in Enum.GetValues<OperatorStage>())
            {
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var scope in scopes.Values)
                {
                    while (!Blocked(scope) && scope.Run.Status == OperatorRunStatus.Running && scope.Run.Stage < stage
                        && (stage != OperatorStage.Classification || scope.Run.ClassificationEnabled))
                    {
                        scope.Run = Require(scope.Run.Advance());
                    }
                }

                foreach (var address in plan.ExecutionOrder.Where(address => nodes[address].Capability.Stage == stage))
                {
                    var scope = scopes[PathKey(address.InvocationPath)];
                    if (Blocked(scope))
                    {
                        continue;
                    }

                    var node = nodes[address];
                    var nodeInputs = ImmutableDictionary.CreateBuilder<string, OperatorValue>(StringComparer.Ordinal);
                    var missing = false;
                    foreach (var input in bindings[address].Inputs)
                    {
                        Read(input.Value).Match(
                            () =>
                            {
                                missing |= node.Capability.Inputs.Single(port => port.Name == input.Key).Required;
                            },
                            value =>
                            {
                                nodeInputs.Add(input.Key, value);
                            });
                    }

                    missing |= plan.Dependencies.Any(dependency => dependency.Required && dependency.Target == address
                        && (!outcomes.TryGetValue(dependency.Source, out var dependencyOutcome)
                            || dependencyOutcome.Status != OperatorNodeStatus.Succeeded));
                    if (missing)
                    {
                        var skipped = new OperatorNodeOutcome(address.NodeId, stage, OperatorNodeStatus.Skipped,
                            ImmutableDictionary<string, OperatorValue>.Empty,
                            new OperatorDiagnostic("operator.dependency.unavailable", "Required input or dependency did not succeed.", address.NodeId))
                        {
                            Inputs = nodeInputs.ToImmutable()
                        };
                        scope.Run = Require(scope.Run.Record(skipped));
                        outcomes.Add(address, skipped);
                        continue;
                    }

                    var access = await _authorization.ValidateAsync(node.Capability, scope.Run.Context, cancellationToken);
                    if (!access.IsValid)
                    {
                        Fail(scope, new OperatorDiagnostic("operator.authorization.denied",
                            access.Match(errors => string.Join("; ", errors), _ => string.Empty), address.NodeId));
                        continue;
                    }

                    if (_executors[node.Capability.Reference] is IOperatorNodeExecutorAvailability { IsAvailable: false })
                    {
                        Fail(scope, new OperatorDiagnostic("operator.capability.unavailable",
                            "The node executor is unavailable.", address.NodeId));
                        continue;
                    }

                    Validation<ImmutableDictionary<string, OperatorValue>> result;
                    try
                    {
                        result = await _executors[node.Capability.Reference].ExecuteAsync(
                            new OperatorNodeExecution(address,
                                new OperatorExecutionNode(node.Node.Id, node.Node.Name, node.Node.Capability),
                                scope.Run.Context, nodeInputs.ToImmutable(),
                                $"{runId.Key}:{runId.Version}:{PathKey(address.InvocationPath)}:{address.NodeId}")
                            {
                                ScopeIdentity = new OperatorExecutionScopeIdentity(
                                    scope.Run.GraphId, scope.Run.Id, rootRun.Id)
                            },
                            cancellationToken);
                    }
                    catch (OperatorExecutionException exception)
                    {
                        result = Invalid<ImmutableDictionary<string, OperatorValue>>(Error($"{exception.Code}: {exception.Message}"));
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    result = result.Bind(values =>
                        values.Any(value => !node.Capability.Outputs.Any(port => port.Name == value.Key)
                            || !OperatorGraphValidationExtensions.IsValidValue(value.Value)
                            || node.Capability.Outputs.Single(port => port.Name == value.Key).Type != value.Value.Type)
                        || node.Capability.Outputs.Any(port => port.Required && !values.ContainsKey(port.Name))
                            ? Invalid<ImmutableDictionary<string, OperatorValue>>(Error("operator.output.invalid"))
                            : Valid(values));
                    var outcome = result.Match(
                        errors => new OperatorNodeOutcome(address.NodeId, stage, OperatorNodeStatus.Failed,
                            ImmutableDictionary<string, OperatorValue>.Empty,
                            new OperatorDiagnostic("operator.node.failed", string.Join("; ", errors), address.NodeId)),
                        values => new OperatorNodeOutcome(address.NodeId, stage, OperatorNodeStatus.Succeeded, values, None))
                        with { Inputs = nodeInputs.ToImmutable() };
                    outcomes.Add(address, outcome);
                    scope.Run = Require(scope.Run.Record(outcome));
                    if (outcome.Status == OperatorNodeStatus.Failed)
                    {
                        _logger.LogWarning("Operator node {NodeId} failed in run {RunId}", address.NodeId, scope.Run.Id);
                        if (node.Node.EffectiveErrorPolicy(scope.Bindings.Plan.Graph.ErrorPolicy) == OperatorErrorPolicy.Stop)
                        {
                            Fail(scope, RequireDiagnostic(outcome.Diagnostic));
                        }
                    }
                }
            }

            foreach (var scope in scopes.Values.OrderByDescending(scope => scope.Bindings.InvocationPath.Length))
            {
                if (Blocked(scope))
                {
                    if (scope.Run.Status == OperatorRunStatus.Running)
                    {
                        scope.Run = Require(scope.Run.Terminate(OperatorRunStatus.Cancelled,
                            new OperatorDiagnostic("operator.ancestor.stopped", "An ancestor graph stopped.", None)));
                    }

                    continue;
                }

                Option<OperatorClassificationReport> report = None;
                scope.Bindings.Classification.ForEach(comparison =>
                {
                    var result = Read(comparison.Expected).Bind(expected =>
                        Read(comparison.Observed).Map(observed => (expected, observed)))
                        .Match(
                            () => Invalid<OperatorClassificationReport>(Error("operator.classification.inputUnavailable")),
                            pair => OperatorClassificationExtensions.Classify(scope.Bindings.Plan,
                                pair.expected, pair.observed, nodeId =>
                                    outcomes.TryGetValue(new OperatorNodeAddress(scope.Bindings.InvocationPath, nodeId), out var outcome)
                                        ? Some(outcome) : None));
                    result.Match(
                        failures =>
                        {
                            GraphError(scope, new OperatorDiagnostic("operator.classification.failed", string.Join("; ", failures), None));
                            report = new OperatorClassificationReport([], []) { IsComplete = false };
                        },
                        value => report = value);
                });
                if (scope.Run.Status != OperatorRunStatus.Running)
                {
                    continue;
                }

                var exported = ImmutableDictionary.CreateBuilder<string, OperatorValue>(StringComparer.Ordinal);
                foreach (var output in scope.Bindings.Outputs)
                {
                    Read(output.Value).Match(
                        () => GraphError(scope, new OperatorDiagnostic("operator.graph.outputUnavailable", "A declared graph output is unavailable.", None)),
                        value => exported.Add(output.Key, value));
                }

                if (scope.Run.Status == OperatorRunStatus.Running)
                {
                    scope.Outputs = exported.ToImmutable();
                    scope.Run = Require(scope.Run.Complete(report)) with { Outputs = scope.Outputs };
                    if (scope.HadFailure)
                    {
                        scope.Run = scope.Run with { Status = OperatorRunStatus.Degraded };
                    }

                    if (scope.Run.Status == OperatorRunStatus.Degraded && !scope.Bindings.InvocationPath.IsEmpty)
                    {
                        scopes[PathKey(scope.Bindings.InvocationPath.Take(scope.Bindings.InvocationPath.Length - 1))].HadFailure = true;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            foreach (var scope in scopes.Values.Where(scope => scope.Run.Status == OperatorRunStatus.Running))
            {
                scope.Run = Require(scope.Run.Terminate(OperatorRunStatus.Cancelled,
                    new OperatorDiagnostic("operator.cancelled", "Execution was cancelled.", None)));
            }

            _logger.LogInformation("Operator run {RunId} was cancelled", runId);
        }

        return new OperatorExecutionResult(
            new OperatorScopeExecution([], root.Run, root.Outputs),
            scopes.Values.Where(scope => !scope.Bindings.InvocationPath.IsEmpty)
                .Select(scope => new OperatorScopeExecution(scope.Bindings.InvocationPath, scope.Run, scope.Outputs)).ToImmutableArray());
    }

    private static string PathKey(IEnumerable<Guid> path) => string.Join("/", path);

    private static T Require<T>(Validation<T> result) =>
        result.Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);

    private static OperatorDiagnostic RequireDiagnostic(Option<OperatorDiagnostic> value) =>
        value.Match(() => throw new InvalidOperationException("Missing failure diagnostic."), diagnostic => diagnostic);
}
