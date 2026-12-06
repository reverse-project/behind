using System.Collections.Immutable;
using Behind.Common;
using Behind.Operator.Common;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Operator.Domain;

public static class OperatorGraphMapExtensions
{
    extension(OperatorGraphMap map)
    {
        public Validation<OperatorGraph> Materialize(IReadOnlyDictionary<Guid, OperatorEntityDocument> entities)
        {
            ArgumentNullException.ThrowIfNull(map);
            ArgumentNullException.ThrowIfNull(entities);
            if (map.Nodes.IsDefault || map.Fixtures.IsDefault || map.Inputs.IsDefault
                || map.Outputs.IsDefault || map.Triggers.IsDefault || map.Dependencies.IsDefault
                || map.Subgraphs.IsDefault)
            {
                return Invalid<OperatorGraph>(Error("operator.map.uninitializedCollection"));
            }

            var errors = new List<Error>();
            var nodes = ImmutableArray.CreateBuilder<OperatorNode>();
            var fixtures = ImmutableArray.CreateBuilder<OperatorFixture>();
            var inputs = ImmutableArray.CreateBuilder<OperatorPort>();
            var outputs = ImmutableArray.CreateBuilder<OperatorGraphOutput>();
            var triggers = ImmutableArray.CreateBuilder<OperatorTrigger>();

            Option<(OperatorEntityDocument Document, T Definition)> Find<T>(Guid key) where T : OperatorEntityDefinition
            {
                if (key == Guid.Empty || !entities.TryGetValue(key, out var document)
                    || document.Id.Key != key || document.Id.Version < 1)
                {
                    errors.Add(Error($"operator.map.entityUnavailable: {key}"));
                    return None;
                }
                if (document.Definition is not T definition)
                {
                    errors.Add(Error($"operator.map.entityTypeMismatch: {key}"));
                    return None;
                }
                return Some((document, definition));
            }

            foreach (var node in map.Nodes)
            {
                if (node.DatasetOperation is { } operation)
                {
                    Find<OperatorDataModelDefinition>(node.EntityId).ForEach(entity =>
                    {
                        var model = new OperatorDataModel(entity.Document.Id, entity.Document.Name, entity.Definition.Fields);
                        if (!model.Validate().IsValid || !Enum.IsDefined(operation))
                        {
                            errors.Add(Error($"operator.map.invalidDataset: {node.EntityId}"));
                            return;
                        }
                        nodes.Add(new OperatorNode(node.Id, entity.Document.Name,
                            OperatorDatasetCapabilities.Create(model, operation).Reference, node.Inputs, node.ErrorPolicy));
                    });
                }
                else
                {
                    Find<OperatorNodeDefinition>(node.EntityId).ForEach(entity =>
                        nodes.Add(new OperatorNode(node.Id, entity.Document.Name, entity.Definition.Capability,
                            entity.Definition.Configuration.ToImmutableDictionary(
                                entry => entry.Key, entry => (OperatorInput)new OperatorLiteralInput(entry.Value))
                                .SetItems(node.Inputs), node.ErrorPolicy)));
                }
            }
            foreach (var fixture in map.Fixtures)
            {
                Find<OperatorFixtureDefinition>(fixture.EntityId).ForEach(entity =>
                    fixtures.Add(new OperatorFixture(fixture.Id, entity.Document.Name, entity.Definition.Value)));
            }
            foreach (var input in map.Inputs)
            {
                Find<OperatorPortDefinition>(input.EntityId).ForEach(entity =>
                    inputs.Add(new OperatorPort(input.Name, entity.Definition.Type, entity.Definition.Required)));
            }
            foreach (var output in map.Outputs)
            {
                Find<OperatorPortDefinition>(output.EntityId).ForEach(entity =>
                    outputs.Add(new OperatorGraphOutput(output.Name, entity.Definition.Type, output.Value)));
            }
            foreach (var trigger in map.Triggers)
            {
                Find<OperatorTriggerDefinition>(trigger.EntityId).ForEach(entity =>
                    triggers.Add(new OperatorTrigger(trigger.Id, entity.Definition.Kind, entity.Definition.Parameters)));
            }

            if (errors.Count != 0)
            {
                return Invalid<OperatorGraph>(errors.ToImmutableArray());
            }

            return new OperatorGraph(map.Id, map.Name, nodes.ToImmutable(), map.Dependencies,
                fixtures.ToImmutable(), triggers.ToImmutable(), map.ErrorPolicy, map.Classification)
            {
                Inputs = inputs.ToImmutable(),
                Outputs = outputs.ToImmutable(),
                Subgraphs = map.Subgraphs,
                Layout = map.Layout
            };
        }
    }
}
