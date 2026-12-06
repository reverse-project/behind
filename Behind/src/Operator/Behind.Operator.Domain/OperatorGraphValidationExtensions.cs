using System.Collections.Immutable;
using Behind.Common;
using Behind.Operator.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Domain;

public static partial class OperatorGraphValidationExtensions
{
    extension(OperatorGraph graph)
    {
        public Validation<OperatorExecutionPlan> Resolve(IEnumerable<OperatorCapability> capabilities, OperatorHost host)
            => graph.Resolve(capabilities, host, []);

        public Validation<OperatorExecutionPlan> Resolve(
            IEnumerable<OperatorCapability> capabilities,
            OperatorHost host,
            IEnumerable<OperatorGraph> childGraphs)
        {
            ArgumentNullException.ThrowIfNull(graph);
            ArgumentNullException.ThrowIfNull(capabilities);
            ArgumentNullException.ThrowIfNull(childGraphs);
            var graphs = new Dictionary<VersionedKey<Guid>, OperatorGraph> { [graph.Id] = graph };
            foreach (var child in childGraphs)
            {
                if (child.Id == graph.Id && child == graph)
                {
                    continue;
                }

                if (!graphs.TryAdd(child.Id, child))
                {
                    return Invalid<OperatorExecutionPlan>(Error("operator.subgraph.duplicateRevision"));
                }
            }

            return ResolveGraph(graph, capabilities.ToImmutableArray(), host, graphs, [])
                .Bind(ValidateComposition);
        }
    }

    private sealed record ResolvedPorts(
        OperatorStage Start,
        OperatorStage End,
        ImmutableArray<OperatorPort> Inputs,
        ImmutableArray<OperatorPort> Outputs,
        bool Subgraph = false);

    private static Validation<OperatorExecutionPlan> ResolveGraph(
        OperatorGraph graph,
        ImmutableArray<OperatorCapability> capabilities,
        OperatorHost host,
        Dictionary<VersionedKey<Guid>, OperatorGraph> graphs,
        ImmutableHashSet<Guid> ancestors)
    {
            if (ancestors.Contains(graph.Id.Key))
            {
                return Invalid<OperatorExecutionPlan>(Error($"operator.subgraph.recursion: {graph.Id}"));
            }

            ancestors = ancestors.Add(graph.Id.Key);
            var definition = graph;
            var errors = new List<Error>();
            if (graph.Nodes.IsDefault || graph.Dependencies.IsDefault || graph.Fixtures.IsDefault
                || graph.Triggers.IsDefault || graph.Inputs.IsDefault || graph.Outputs.IsDefault
                || graph.Subgraphs.IsDefault || graph.ReusedNodes.IsDefault)
            {
                return Invalid<OperatorExecutionPlan>(Error("operator.graph.uninitializedCollection"));
            }

            var reusedNodes = ImmutableArray.CreateBuilder<OperatorNode>();
            foreach (var reuse in graph.ReusedNodes)
            {
                ResolveDefinition(graph, reuse.Definition, graphs, []).Match(
                    failures => errors.AddRange(failures),
                    source => reusedNodes.Add(CreateReusedNode(reuse, source)));
            }

            graph = graph with { Nodes = graph.Nodes.AddRange(reusedNodes) };
            if (string.IsNullOrWhiteSpace(graph.Name) || graph.Id.Version < 0
                || !Enum.IsDefined(graph.ErrorPolicy) || !Enum.IsDefined(host))
            {
                errors.Add(Error("operator.graph.invalidDefinition"));
            }

            if (!IsValidPorts(graph.Inputs)
                || graph.Outputs.Any(output => string.IsNullOrWhiteSpace(output.Name) || !Enum.IsDefined(output.Type))
                || graph.Outputs.Select(output => output.Name).Distinct(StringComparer.Ordinal).Count() != graph.Outputs.Length)
            {
                errors.Add(Error("operator.graph.invalidInterface"));
            }

            var catalog = new Dictionary<OperatorCapabilityReference, OperatorCapability>();
            foreach (var capability in capabilities)
            {
                if (!IsValidCapability(capability) || !catalog.TryAdd(capability.Reference, capability))
                {
                    errors.Add(Error("operator.capability.invalidOrDuplicate"));
                }
            }

            var nodes = new Dictionary<Guid, OperatorNode>();
            var resolved = new Dictionary<Guid, OperatorCapability>();
            foreach (var node in graph.Nodes)
            {
                if (node.Id == Guid.Empty || !nodes.TryAdd(node.Id, node))
                {
                    errors.Add(Error($"operator.node.invalidOrDuplicate: {node.Id}"));
                    continue;
                }

                if (string.IsNullOrWhiteSpace(node.Name)
                    || node.ErrorPolicy.Match(() => false, policy => !Enum.IsDefined(policy)))
                {
                    errors.Add(Error($"operator.node.invalidDefinition: {node.Id}"));
                }

                if (!catalog.TryGetValue(node.Capability, out var capability))
                {
                    errors.Add(Error($"operator.capability.unavailable: {node.Id}"));
                    continue;
                }

                resolved.Add(node.Id, capability);
                if (!capability.Hosts.Contains(host))
                {
                    errors.Add(Error($"operator.capability.unsupportedHost: {node.Id}"));
                }

                if (capability.Stage == OperatorStage.Classification
                    && graph.Classification.Match(() => true, _ => false))
                {
                    errors.Add(Error($"operator.classification.disabled: {node.Id}"));
                }
            }

            var ports = resolved.ToDictionary(entry => entry.Key, entry =>
                new ResolvedPorts(entry.Value.Stage, entry.Value.Stage, entry.Value.Inputs, entry.Value.Outputs));
            var subgraphs = new Dictionary<Guid, OperatorSubgraphStep>();
            foreach (var invocation in graph.Subgraphs)
            {
                if (invocation.Id == Guid.Empty || nodes.ContainsKey(invocation.Id) || subgraphs.ContainsKey(invocation.Id)
                    || string.IsNullOrWhiteSpace(invocation.Name)
                    || invocation.ChildGraphId.Key == Guid.Empty || invocation.ChildGraphId.Version < 0
                    || invocation.ErrorPolicy.Match(() => false, policy => !Enum.IsDefined(policy)))
                {
                    errors.Add(Error($"operator.subgraph.invalidInvocation: {invocation.Id}"));
                    continue;
                }

                if (!graphs.TryGetValue(invocation.ChildGraphId, out var child))
                {
                    errors.Add(Error($"operator.subgraph.unavailable: {invocation.ChildGraphId}"));
                    continue;
                }

                var childResult = ResolveGraph(child, capabilities, host, graphs, ancestors);
                childResult.Match(
                    childErrors =>
                    {
                        foreach (var error in childErrors)
                        {
                            errors.Add(Error($"operator.subgraph.childInvalid: {invocation.Id}: {error}"));
                        }
                    },
                    childPlan =>
                    {
                        var start = childPlan.Steps.IsEmpty ? OperatorStage.Resolution : childPlan.Steps.Min(step => step.StartStage);
                        var end = childPlan.Steps.IsEmpty ? OperatorStage.Resolution : childPlan.Steps.Max(step => step.EndStage);
                        if (child.Classification.Match(() => false, _ => true))
                        {
                            end = OperatorStage.Classification;
                        }

                        var outputs = ImmutableArray.CreateBuilder<OperatorPort>();
                        foreach (var mapping in invocation.OutputMappings)
                        {
                            var output = child.Outputs.FirstOrDefault(output => output.Name == mapping.Value);
                            if (string.IsNullOrWhiteSpace(mapping.Key) || output is null)
                            {
                                errors.Add(Error($"operator.subgraph.invalidOutputMapping: {invocation.Id}/{mapping.Key}"));
                            }
                            else
                            {
                                outputs.Add(new OperatorPort(mapping.Key, output.Type, false));
                            }
                        }

                        subgraphs.Add(invocation.Id, new OperatorSubgraphStep(invocation, childPlan, start, end));
                        ports.Add(invocation.Id, new ResolvedPorts(start, end, child.Inputs, outputs.ToImmutable(), true));
                    });
            }

            var fixtures = new Dictionary<Guid, OperatorFixture>();
            foreach (var fixture in graph.Fixtures)
            {
                if (fixture.Id == Guid.Empty || !fixtures.TryAdd(fixture.Id, fixture)
                    || string.IsNullOrWhiteSpace(fixture.Name) || !IsValidValue(fixture.Value))
                {
                    errors.Add(Error($"operator.fixture.invalidOrDuplicate: {fixture.Id}"));
                }
            }

            var triggerIds = new HashSet<Guid>();
            foreach (var trigger in graph.Triggers)
            {
                if (trigger.Id == Guid.Empty || !triggerIds.Add(trigger.Id) || !Enum.IsDefined(trigger.Kind)
                    || trigger.Parameters.Any(parameter =>
                        string.IsNullOrWhiteSpace(parameter.Key) || !IsValidValue(parameter.Value)))
                {
                    errors.Add(Error($"operator.trigger.invalidOrDuplicate: {trigger.Id}"));
                }
            }

            var dependencies = new HashSet<OperatorDependency>();
            foreach (var dependency in graph.Dependencies)
            {
                AddDependency(dependency, ports, dependencies, errors);
            }

            foreach (var node in nodes.Values)
            {
                if (!resolved.TryGetValue(node.Id, out var capability))
                {
                    continue;
                }

                foreach (var input in node.Inputs)
                {
                    var port = capability.Inputs.FirstOrDefault(port => port.Name == input.Key);
                    if (port is null)
                    {
                        errors.Add(Error($"operator.input.unknownPort: {node.Id}/{input.Key}"));
                        continue;
                    }

                    ValidateInput(input.Value, port.Type, capability.Stage, node.Id,
                        fixtures, ports, graph.Inputs, dependencies, errors);
                }

                foreach (var port in capability.Inputs)
                {
                    if (port.Required && !node.Inputs.ContainsKey(port.Name))
                    {
                        errors.Add(Error($"operator.input.required: {node.Id}/{port.Name}"));
                    }
                }
            }

            foreach (var step in subgraphs.Values)
            {
                var invocation = step.Invocation;
                var childPorts = ports[invocation.Id];
                foreach (var input in invocation.Inputs)
                {
                    var port = childPorts.Inputs.FirstOrDefault(port => port.Name == input.Key);
                    if (port is null)
                    {
                        errors.Add(Error($"operator.subgraph.unknownInput: {invocation.Id}/{input.Key}"));
                    }
                    else
                    {
                        ValidateInput(input.Value, port.Type, OperatorStage.Classification, None,
                            fixtures, ports, graph.Inputs, dependencies, errors, true);
                    }
                }

                foreach (var port in childPorts.Inputs)
                {
                    if (port.Required && !invocation.Inputs.ContainsKey(port.Name))
                    {
                        errors.Add(Error($"operator.subgraph.requiredInput: {invocation.Id}/{port.Name}"));
                    }
                }
            }

            foreach (var output in graph.Outputs)
            {
                ValidateInput(output.Value, output.Type, OperatorStage.Classification,
                    None, fixtures, ports, graph.Inputs, dependencies, errors, true);
            }

            graph.Classification.ForEach(classification =>
            {
                if (classification.MatchingKeys.IsDefaultOrEmpty
                    || classification.MatchingKeys.Any(string.IsNullOrWhiteSpace)
                    || classification.MatchingKeys.Distinct(StringComparer.Ordinal).Count() != classification.MatchingKeys.Length
                    || classification.RuleNodes.IsDefault
                    || classification.RuleNodes.Distinct().Count() != classification.RuleNodes.Length)
                {
                    errors.Add(Error("operator.classification.invalidDefinition"));
                }

                ValidateInput(classification.Expected, OperatorDataType.List, OperatorStage.Classification,
                    None, fixtures, ports, graph.Inputs, dependencies, errors);
                ValidateInput(classification.Observed, OperatorDataType.List, OperatorStage.Classification,
                    None, fixtures, ports, graph.Inputs, dependencies, errors);
                if (!classification.RuleNodes.IsDefault)
                {
                    foreach (var ruleId in classification.RuleNodes)
                    {
                        if (!resolved.TryGetValue(ruleId, out var rule) || rule.Stage != OperatorStage.Classification
                            || rule.Kind is not (OperatorNodeKind.ClassificationRule or OperatorNodeKind.Ignore))
                        {
                            errors.Add(Error($"operator.classification.invalidRule: {ruleId}"));
                        }
                    }
                }
            });

            if (errors.Count > 0)
            {
                return Invalid<OperatorExecutionPlan>(errors.ToImmutableArray());
            }

            var incoming = ports.Keys.ToDictionary(id => id, _ => 0);
            var outgoing = ports.Keys.ToDictionary(id => id, _ => new List<Guid>());
            foreach (var dependency in dependencies)
            {
                incoming[dependency.Target]++;
                outgoing[dependency.Source].Add(dependency.Target);
            }

            var ready = new PriorityQueue<Guid, (OperatorStage Stage, int Index)>();
            var positions = graph.Nodes.Select(node => node.Id).Concat(graph.Subgraphs.Select(invocation => invocation.Id))
                .Select((id, index) => (id, index)).ToDictionary(item => item.id, item => item.index);
            foreach (var id in ports.Keys)
            {
                if (incoming[id] == 0)
                {
                    ready.Enqueue(id, (ports[id].Start, positions[id]));
                }
            }

            var plan = ImmutableArray.CreateBuilder<OperatorPlannedNode>();
            var steps = ImmutableArray.CreateBuilder<OperatorPlanStep>();
            while (ready.TryDequeue(out var id, out _))
            {
                if (subgraphs.TryGetValue(id, out var subgraph))
                {
                    steps.Add(subgraph);
                }
                else
                {
                    var plannedNode = new OperatorPlannedNode(nodes[id], resolved[id]);
                    plan.Add(plannedNode);
                    steps.Add(new OperatorNodeStep(plannedNode));
                }
                foreach (var target in outgoing[id])
                {
                    incoming[target]--;
                    if (incoming[target] == 0)
                    {
                        ready.Enqueue(target, (ports[target].Start, positions[target]));
                    }
                }
            }

            if (steps.Count != ports.Count)
            {
                return Invalid<OperatorExecutionPlan>(Error("operator.graph.cycle"));
            }

            return new OperatorExecutionPlan(definition, plan.ToImmutable()) { Steps = steps.ToImmutable() };
    }

    private static bool IsValidCapability(OperatorCapability capability) =>
        capability.Reference.Key.IndexOf('.') > 0
        && !string.IsNullOrWhiteSpace(capability.NameKey)
        && Enum.IsDefined(capability.Kind)
        && Enum.IsDefined(capability.Stage)
        && Enum.IsDefined(capability.RetrySafety)
        && !capability.Inputs.IsDefault && !capability.Outputs.IsDefault
        && IsValidPorts(capability.Inputs) && IsValidPorts(capability.Outputs)
        && capability.Hosts.Count > 0 && capability.Hosts.All(host => Enum.IsDefined(host))
        && !capability.RequiredPermissions.IsDefault
        && capability.RequiredPermissions.All(permission => !string.IsNullOrWhiteSpace(permission))
        && (!capability.HasSideEffects || capability.Stage == OperatorStage.Execution)
        && (capability.Kind != OperatorNodeKind.Query || capability.Stage == OperatorStage.DataCollection)
        && (capability.Kind != OperatorNodeKind.ClassificationRule || capability.Stage == OperatorStage.Classification);

    private static bool IsValidPorts(ImmutableArray<OperatorPort> ports) =>
        ports.All(port => !string.IsNullOrWhiteSpace(port.Name) && Enum.IsDefined(port.Type))
        && ports.Select(port => port.Name).Distinct(StringComparer.Ordinal).Count() == ports.Length;

    internal static bool IsValidValue(OperatorValue value) => value switch
    {
        OperatorText text => text.Value is not null,
        OperatorTextList texts => !texts.Values.IsDefault && texts.Values.All(text => text is not null),
        OperatorSecretReference secret => !string.IsNullOrWhiteSpace(secret.Provider) && !string.IsNullOrWhiteSpace(secret.Key),
        OperatorList list => !list.Values.IsDefault && list.Values.All(IsValidValue),
        OperatorObject item => item.Values is not null
            && item.Values.All(field => !string.IsNullOrWhiteSpace(field.Key) && IsValidValue(field.Value)),
        OperatorNumber or OperatorBoolean or OperatorDate or OperatorTime or OperatorDateTime => true,
        _ => false
    };

    private static void AddDependency(
        OperatorDependency dependency,
        Dictionary<Guid, ResolvedPorts> resolved,
        HashSet<OperatorDependency> dependencies,
        List<Error> errors)
    {
        if (!resolved.TryGetValue(dependency.Source, out var source)
            || !resolved.TryGetValue(dependency.Target, out var target))
        {
            errors.Add(Error($"operator.dependency.missingNode: {dependency.Source}/{dependency.Target}"));
        }
        else if (source.End > target.Start)
        {
            errors.Add(Error($"operator.dependency.backwardStage: {dependency.Source}/{dependency.Target}"));
        }
        else
        {
            dependencies.Add(dependency);
        }
    }

    private static void ValidateInput(
        OperatorInput input,
        OperatorDataType expectedType,
        OperatorStage targetStage,
        Option<Guid> targetNode,
        Dictionary<Guid, OperatorFixture> fixtures,
        Dictionary<Guid, ResolvedPorts> resolved,
        ImmutableArray<OperatorPort> graphInputs,
        HashSet<OperatorDependency> dependencies,
        List<Error> errors,
        bool graphOutput = false)
    {
        Option<OperatorDataType> type = None;
        switch (input)
        {
            case OperatorEntityInput:
                return;
            case OperatorLiteralInput literal when IsValidValue(literal.Value):
                type = literal.Value.Type;
                break;
            case OperatorFixtureInput fixture when fixtures.TryGetValue(fixture.FixtureId, out var value):
                type = value.Value.Type;
                break;
            case OperatorGraphInput graphInput:
                var publicPort = graphInputs.FirstOrDefault(port => port.Name == graphInput.Port);
                if (publicPort is not null)
                {
                    type = publicPort.Type;
                }

                break;
            case OperatorOutputInput output when resolved.TryGetValue(output.NodeId, out var source):
                var port = source.Outputs.FirstOrDefault(port => port.Name == output.Port);
                if (port is not null)
                {
                    type = port.Type;
                }

                if (!source.Subgraph && (source.End > targetStage
                    || (!graphOutput && targetNode.Match(() => source.End == OperatorStage.Classification, _ => false))))
                {
                    errors.Add(Error($"operator.input.backwardStage: {output.NodeId}/{output.Port}"));
                }

                if (!source.Subgraph)
                {
                    targetNode.ForEach(target =>
                        AddDependency(new OperatorDependency(output.NodeId, target), resolved, dependencies, errors));
                }
                break;
        }

        if (type.Match(() => true, actual => actual != expectedType))
        {
            errors.Add(Error("operator.input.missingOrIncompatible"));
        }
    }
}
