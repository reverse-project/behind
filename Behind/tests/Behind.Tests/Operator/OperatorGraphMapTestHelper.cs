using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Behind.Common;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

internal static class OperatorGraphMapTestHelper
{
    public static async Task<VersionedSaveResult> Save(
        OperatorTestContext context,
        OperatorGraph graph,
        ImmutableArray<OperatorGraph> children,
        long expectedVersion)
    {
        var entities = new OperatorEntityCommands(context, context.RunStorage);
        foreach (var child in children.Reverse())
        {
            var result = await SaveGraph(child, 0, skipExisting: true);
            if (result is not VersionedSaveResult.Saved)
            {
                return result;
            }
        }
        return await SaveGraph(graph, expectedVersion, skipExisting: false);

        async Task<VersionedSaveResult> SaveGraph(OperatorGraph source, long expected, bool skipExisting)
        {
            var entityDocuments = new List<OperatorEntityDocument>();
            var map = ToMap(source, entityDocuments);
            foreach (var entity in entityDocuments)
            {
                var existingEntity = await context.OperatorEntities.OfVersion(entity.Id).AsNoTracking()
                    .SingleOrDefaultAsync();
                if (existingEntity is not null)
                {
                    if (JsonSerializer.Serialize(existingEntity.Document) != JsonSerializer.Serialize(entity))
                    {
                        return new VersionedSaveResult.VersionConflict();
                    }
                    continue;
                }

                var entityResult = await entities.Save(entity, 0);
                if (entityResult is not VersionedSaveResult.Saved)
                {
                    return entityResult;
                }
            }

            var document = new OperatorGraphMapDocument(map);
            var existingGraph = await context.OperatorGraphs.OfVersion(source.Id).AsNoTracking()
                .SingleOrDefaultAsync();
            if (skipExisting && existingGraph is not null)
            {
                return JsonSerializer.Serialize(existingGraph.Content) == JsonSerializer.Serialize(document)
                    ? new VersionedSaveResult.Saved(source.Id)
                    : new VersionedSaveResult.VersionConflict();
            }
            return await new OperatorGraphCommands(context, context.ModuleFiles).Save(document, expected);
        }

        static OperatorGraphMap ToMap(OperatorGraph source, List<OperatorEntityDocument> entityDocuments)
        {
            var nodes = ImmutableArray.CreateBuilder<OperatorMappedNode>();
            foreach (var node in source.Nodes)
            {
                var entity = new OperatorEntityDocument(new VersionedKey<Guid>(EntityId(source.Id.Key, "node", node.Id), 1), node.Name,
                    new OperatorNodeDefinition(node.Capability));
                entityDocuments.Add(entity);
                nodes.Add(new OperatorMappedNode(node.Id, entity.Id.Key, node.Inputs, node.ErrorPolicy));
            }

            var fixtures = ImmutableArray.CreateBuilder<OperatorMappedFixture>();
            foreach (var fixture in source.Fixtures)
            {
                var entity = new OperatorEntityDocument(new VersionedKey<Guid>(EntityId(source.Id.Key, "fixture", fixture.Id), 1), fixture.Name,
                    new OperatorFixtureDefinition(fixture.Value));
                entityDocuments.Add(entity);
                fixtures.Add(new OperatorMappedFixture(fixture.Id, entity.Id.Key));
            }

            var inputs = ImmutableArray.CreateBuilder<OperatorMappedInput>();
            foreach (var input in source.Inputs)
            {
                var entity = new OperatorEntityDocument(new VersionedKey<Guid>(EntityId(source.Id.Key, "input", input.Name), 1), input.Name,
                    new OperatorPortDefinition(input.Type, input.Required));
                entityDocuments.Add(entity);
                inputs.Add(new OperatorMappedInput(entity.Id.Key, input.Name));
            }

            var outputs = ImmutableArray.CreateBuilder<OperatorMappedOutput>();
            foreach (var output in source.Outputs)
            {
                var entity = new OperatorEntityDocument(new VersionedKey<Guid>(EntityId(source.Id.Key, "output", output.Name), 1), output.Name,
                    new OperatorPortDefinition(output.Type, true));
                entityDocuments.Add(entity);
                outputs.Add(new OperatorMappedOutput(entity.Id.Key, output.Name, output.Value));
            }

            var triggers = ImmutableArray.CreateBuilder<OperatorMappedTrigger>();
            foreach (var trigger in source.Triggers)
            {
                var entity = new OperatorEntityDocument(new VersionedKey<Guid>(EntityId(source.Id.Key, "trigger", trigger.Id), 1), trigger.Kind.ToString(),
                    new OperatorTriggerDefinition(trigger.Kind, trigger.Parameters));
                entityDocuments.Add(entity);
                triggers.Add(new OperatorMappedTrigger(trigger.Id, entity.Id.Key));
            }

            return new OperatorGraphMap(source.Id, source.Name, nodes.ToImmutable(), fixtures.ToImmutable(),
                inputs.ToImmutable(), outputs.ToImmutable(), triggers.ToImmutable(), source.Dependencies,
                source.Subgraphs, source.ErrorPolicy, source.Classification)
            {
                Layout = source.Layout ?? ImmutableDictionary<string, OperatorCanvasPosition>.Empty
            };
        }

    }

    private static Guid EntityId(Guid graphId, string kind, Guid id) =>
        EntityId(graphId, kind, id.ToString("N"));

    private static Guid EntityId(Guid graphId, string kind, string key) =>
        new(SHA256.HashData(Encoding.UTF8.GetBytes($"{graphId:N}:{kind}:{key}"))[..16]);

    public static OperatorGraphMapDocument Map(OperatorGraph graph) =>
        new(new OperatorGraphMap(graph.Id, graph.Name, [], [], [], [], [], graph.Dependencies,
            graph.Subgraphs, graph.ErrorPolicy, graph.Classification)
        {
            Layout = graph.Layout ?? ImmutableDictionary<string, OperatorCanvasPosition>.Empty
        });
}
