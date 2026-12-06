using System.Collections.Immutable;
using Behind.Common;
using Behind.Operator.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Domain;

public static partial class OperatorGraphValidationExtensions
{
    private static Validation<OperatorNode> ResolveDefinition(
        OperatorGraph graph,
        OperatorEntityReference reference,
        Dictionary<VersionedKey<Guid>, OperatorGraph> graphs,
        ImmutableHashSet<(VersionedKey<Guid> GraphId, Guid NodeId)> visited)
    {
        if (reference.InvocationPath.IsDefault || reference.Entity is not OperatorNodeEntity entity)
        {
            return Invalid<OperatorNode>(Error("operator.subgraph.invalidDefinitionReference"));
        }

        var current = graph;
        foreach (var invocationId in reference.InvocationPath)
        {
            if (current.Subgraphs.IsDefault)
            {
                return Invalid<OperatorNode>(Error("operator.graph.uninitializedCollection"));
            }

            var invocation = current.Subgraphs.FirstOrDefault(item => item.Id == invocationId);
            if (invocation is null || !graphs.TryGetValue(invocation.ChildGraphId, out var child))
            {
                return Invalid<OperatorNode>(Error("operator.subgraph.unavailableDefinition"));
            }

            current = child;
        }

        if (current.Nodes.IsDefault)
        {
            return Invalid<OperatorNode>(Error("operator.graph.uninitializedCollection"));
        }

        var identity = (current.Id, entity.NodeId);
        if (visited.Contains(identity))
        {
            return Invalid<OperatorNode>(Error("operator.subgraph.definitionReferenceCycle"));
        }

        var node = current.Nodes.FirstOrDefault(item => item.Id == entity.NodeId);
        if (node is null)
        {
            if (!current.ReusedNodes.IsDefault)
            {
                var reuse = current.ReusedNodes.FirstOrDefault(item => item.Id == entity.NodeId);
                if (reuse is not null)
                {
                    return ResolveDefinition(current, reuse.Definition, graphs, visited.Add(identity))
                        .Map(source => CreateReusedNode(reuse, source));
                }
            }

            return Invalid<OperatorNode>(Error("operator.subgraph.unavailableDefinition"));
        }

        return node;
    }

    private static OperatorNode CreateReusedNode(OperatorNodeReuse reuse, OperatorNode source)
    {
        var inputs = source.Inputs.ToImmutableDictionary(
            input => input.Key,
            input => (OperatorInput)new OperatorEntityInput(
                new OperatorEntityReference(reuse.Definition.InvocationPath,
                    new OperatorNodeInputEntity(source.Id, input.Key))));
        return new OperatorNode(reuse.Id, reuse.Name, source.Capability,
            inputs.SetItems(reuse.Inputs), reuse.ErrorPolicy);
    }

    private sealed record CompositionScope(
        OperatorExecutionPlan Plan,
        ImmutableArray<Guid> Path,
        Option<CompositionScope> Parent,
        Option<OperatorSubgraphInvocation> Invocation)
    {
        public Dictionary<Guid, CompositionScope> Children { get; } = [];

        public string Key => string.Join("/", Path);
    }

    private sealed record CompositionValue(OperatorDataType Type, ImmutableArray<string> Sources, OperatorValueSource Binding);

    private static Validation<OperatorExecutionPlan> ValidateComposition(OperatorExecutionPlan plan)
    {
        var scopes = new List<CompositionScope>();
        var nodes = new Dictionary<string, (CompositionScope Scope, OperatorPlannedNode Node, OperatorNodeAddress Address)>();
        var errors = new List<Error>();
        var dependencies = new HashSet<(string Source, string Target, bool Required)>();
        var bindings = ImmutableArray.CreateBuilder<OperatorNodeBindings>();
        var scopeBindings = ImmutableArray.CreateBuilder<OperatorScopeBindings>();
        AddScope(plan, [], None, None);

        CompositionScope AddScope(
            OperatorExecutionPlan current,
            ImmutableArray<Guid> path,
            Option<CompositionScope> parent,
            Option<OperatorSubgraphInvocation> invocation)
        {
            var scope = new CompositionScope(current, path, parent, invocation);
            scopes.Add(scope);
            foreach (var node in current.Nodes)
            {
                nodes.Add(NodeKey(scope, node.Node.Id), (scope, node, new OperatorNodeAddress(path, node.Node.Id)));
            }

            foreach (var step in current.Steps.OfType<OperatorSubgraphStep>())
            {
                scope.Children.Add(step.Id, AddScope(step.ChildPlan, path.Add(step.Id), scope, step.Invocation));
            }

            return scope;
        }

        void Check(Validation<CompositionValue> result, OperatorDataType expected, Option<string> target, bool required = true)
        {
            result.Match(
                failures => errors.AddRange(failures),
                value =>
                {
                    if (value.Type != expected)
                    {
                        errors.Add(Error("operator.input.missingOrIncompatible"));
                    }

                    target.ForEach(targetKey =>
                    {
                        foreach (var source in value.Sources)
                        {
                            if (nodes[source].Node.Capability.Stage > nodes[targetKey].Node.Capability.Stage)
                            {
                                errors.Add(Error("operator.input.backwardStage"));
                            }

                            dependencies.Add((source, targetKey, required));
                        }
                    });
                });
        }

        foreach (var entry in nodes)
        {
            var node = entry.Value.Node;
            var inputs = ImmutableDictionary.CreateBuilder<string, OperatorValueSource>(StringComparer.Ordinal);
            foreach (var input in node.Node.Inputs)
            {
                var port = node.Capability.Inputs.Single(port => port.Name == input.Key);
                var result = ReadInput(entry.Value.Scope, input.Value, []);
                Check(result, port.Type, entry.Key, port.Required);
                result.ForEach(value => inputs.Add(input.Key, value.Binding));
            }

            bindings.Add(new OperatorNodeBindings(entry.Value.Address, inputs.ToImmutable()));
        }

        foreach (var scope in scopes)
        {
            var outputs = ImmutableDictionary.CreateBuilder<string, OperatorValueSource>(StringComparer.Ordinal);
            Option<OperatorClassificationBindings> comparison = None;
            foreach (var output in scope.Plan.Graph.Outputs)
            {
                var result = ReadInput(scope, output.Value, []);
                Check(result, output.Type, None);
                result.ForEach(value => outputs.Add(output.Name, value.Binding));
            }

            foreach (var child in scope.Children.Values)
            {
                child.Invocation.ForEach(invocation =>
                {
                    foreach (var input in invocation.Inputs)
                    {
                        var port = child.Plan.Graph.Inputs.Single(port => port.Name == input.Key);
                        Check(ReadInput(scope, input.Value, []), port.Type, None);
                    }
                });
            }

            scope.Plan.Graph.Classification.ForEach(classification =>
            {
                ReadInput(scope, classification.Expected, []).Bind(expected =>
                    ReadInput(scope, classification.Observed, []).Map(observed =>
                        new OperatorClassificationBindings(expected.Binding, observed.Binding)))
                    .ForEach(value => comparison = value);
                foreach (var input in new[] { classification.Expected, classification.Observed })
                {
                    var result = ReadInput(scope, input, []);
                    Check(result, OperatorDataType.List, None);
                    result.Match(
                        _ => { },
                        value =>
                        {
                            if (value.Sources.Any(source => nodes[source].Node.Capability.Stage == OperatorStage.Classification))
                            {
                                errors.Add(Error("operator.input.backwardStage"));
                            }
                        });

                }
            });

            scopeBindings.Add(new OperatorScopeBindings(scope.Path, scope.Plan, scope.Invocation, outputs.ToImmutable(), comparison));

            foreach (var dependency in scope.Plan.Graph.Dependencies)
            {
                foreach (var source in ContainedNodes(scope, dependency.Source))
                {
                    foreach (var target in ContainedNodes(scope, dependency.Target))
                    {
                        dependencies.Add((source, target, true));
                    }
                }
            }
        }

        if (errors.Count > 0)
        {
            return Invalid<OperatorExecutionPlan>(errors.ToImmutableArray());
        }

        var incoming = nodes.Keys.ToDictionary(key => key, _ => 0);
        var outgoing = nodes.Keys.ToDictionary(key => key, _ => new List<string>());
        foreach (var dependency in dependencies)
        {
            incoming[dependency.Target]++;
            outgoing[dependency.Source].Add(dependency.Target);
        }

        var ready = new PriorityQueue<string, (OperatorStage Stage, int Index)>();
        var positions = nodes.Keys.Select((key, index) => (key, index)).ToDictionary(item => item.key, item => item.index);
        foreach (var key in nodes.Keys)
        {
            if (incoming[key] == 0)
            {
                ready.Enqueue(key, (nodes[key].Node.Capability.Stage, positions[key]));
            }
        }

        var order = ImmutableArray.CreateBuilder<OperatorNodeAddress>();
        while (ready.TryDequeue(out var key, out _))
        {
            order.Add(nodes[key].Address);
            foreach (var target in outgoing[key])
            {
                incoming[target]--;
                if (incoming[target] == 0)
                {
                    ready.Enqueue(target, (nodes[target].Node.Capability.Stage, positions[target]));
                }
            }
        }

        if (order.Count != nodes.Count)
        {
            return Invalid<OperatorExecutionPlan>(Error("operator.graph.cycle"));
        }

        return plan with
        {
            ExecutionOrder = order.ToImmutable(),
            Bindings = bindings.ToImmutable(),
            Scopes = scopeBindings.ToImmutable(),
            Dependencies = dependencies.OrderBy(dependency => dependency.Source, StringComparer.Ordinal)
                .ThenBy(dependency => dependency.Target, StringComparer.Ordinal).Select(dependency =>
                new OperatorPlanDependency(nodes[dependency.Source].Address, nodes[dependency.Target].Address, dependency.Required)).ToImmutableArray()
        };

        IEnumerable<string> ContainedNodes(CompositionScope scope, Guid id)
        {
            var key = NodeKey(scope, id);
            if (nodes.ContainsKey(key))
            {
                return [key];
            }

            if (scope.Children.TryGetValue(id, out var child))
            {
                var prefix = $"{child.Key}:";
                var nestedPrefix = $"{child.Key}/";
                return nodes.Keys.Where(candidate =>
                    candidate.StartsWith(prefix, StringComparison.Ordinal) || candidate.StartsWith(nestedPrefix, StringComparison.Ordinal));
            }

            return [];
        }

        Validation<CompositionValue> ReadInput(
            CompositionScope scope,
            OperatorInput input,
            ImmutableHashSet<(string Scope, OperatorGraphEntity Entity)> visited)
        {
            switch (input)
            {
                case OperatorLiteralInput literal when IsValidValue(literal.Value):
                    return new CompositionValue(literal.Value.Type, [], new OperatorConstantSource(literal.Value));
                case OperatorFixtureInput fixture:
                    return ReadEntity(scope, new OperatorFixtureEntity(fixture.FixtureId), visited);
                case OperatorGraphInput port:
                    return ReadEntity(scope, new OperatorGraphInputEntity(port.Port), visited);
                case OperatorOutputInput output:
                    return ReadEntity(scope, new OperatorNodeOutputEntity(output.NodeId, output.Port), visited);
                case OperatorEntityInput entity when !entity.Reference.InvocationPath.IsDefault:
                    var current = scope;
                    foreach (var invocationId in entity.Reference.InvocationPath)
                    {
                        if (!current.Children.TryGetValue(invocationId, out var child))
                        {
                            return Invalid<CompositionValue>(Error("operator.subgraph.missingEntityPath"));
                        }

                        current = child;
                    }

                    return ReadEntity(current, entity.Reference.Entity, visited);
                default:
                    return Invalid<CompositionValue>(Error("operator.input.missingOrIncompatible"));
            }
        }

        Validation<CompositionValue> ReadEntity(
            CompositionScope scope,
            OperatorGraphEntity entity,
            ImmutableHashSet<(string Scope, OperatorGraphEntity Entity)> visited)
        {
            var identity = (scope.Key, entity);
            if (visited.Contains(identity))
            {
                return Invalid<CompositionValue>(Error("operator.subgraph.entityReferenceCycle"));
            }

            visited = visited.Add(identity);
            switch (entity)
            {
                case OperatorFixtureEntity fixture:
                    var value = scope.Plan.Graph.Fixtures.FirstOrDefault(item => item.Id == fixture.FixtureId);
                    if (value is not null && IsValidValue(value.Value))
                    {
                        return new CompositionValue(value.Value.Type, [], new OperatorConstantSource(value.Value));
                    }

                    break;
                case OperatorGraphInputEntity input:
                    var port = scope.Plan.Graph.Inputs.FirstOrDefault(item => item.Name == input.Port);
                    if (port is not null)
                    {
                        return scope.Invocation.Match<Validation<CompositionValue>>(
                            () => new CompositionValue(port.Type, [], new OperatorParameterSource(port.Name, port.Type)),
                            invocation => invocation.Inputs.TryGetValue(input.Port, out var binding)
                                ? scope.Parent.Match(
                                    () => Invalid<CompositionValue>(Error("operator.subgraph.missingParent")),
                                    parent => ReadInput(parent, binding, visited))
                                : new CompositionValue(port.Type, [], new OperatorParameterSource(
                                    $"{scope.Key}/{port.Name}", port.Type)));
                    }

                    break;
                case OperatorGraphOutputEntity output:
                    var graphOutput = scope.Plan.Graph.Outputs.FirstOrDefault(item => item.Name == output.Port);
                    if (graphOutput is not null)
                    {
                        return ReadInput(scope, graphOutput.Value, visited);
                    }

                    break;
                case OperatorNodeInputEntity input:
                    if (nodes.TryGetValue(NodeKey(scope, input.NodeId), out var nodeInput)
                        && nodeInput.Node.Node.Inputs.TryGetValue(input.Port, out var binding))
                    {
                        return ReadInput(scope, binding, visited);
                    }

                    break;
                case OperatorNodeOutputEntity output:
                    var key = NodeKey(scope, output.NodeId);
                    if (nodes.TryGetValue(key, out var nodeOutput))
                    {
                        var outputPort = nodeOutput.Node.Capability.Outputs.FirstOrDefault(item => item.Name == output.Port);
                        if (outputPort is not null)
                        {
                            return new CompositionValue(outputPort.Type, [key],
                                new OperatorOutputSource(nodeOutput.Address, outputPort.Name));
                        }
                    }
                    else if (scope.Children.TryGetValue(output.NodeId, out var child))
                    {
                        return child.Invocation.Match(
                            () => Invalid<CompositionValue>(Error("operator.subgraph.missingInvocation")),
                            invocation => invocation.OutputMappings.TryGetValue(output.Port, out var mapped)
                                ? ReadEntity(child, new OperatorGraphOutputEntity(mapped), visited)
                                : Invalid<CompositionValue>(Error("operator.subgraph.missingOutputMapping")));
                    }

                    break;
            }

            return Invalid<CompositionValue>(Error("operator.subgraph.missingEntityOrValue"));
        }
    }

    private static string NodeKey(CompositionScope scope, Guid id) => $"{scope.Key}:{id}";
}
