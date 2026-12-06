using System.Collections.Immutable;
using Behind.Common;
using Behind.Common.Database;
using Behind.Core.Database;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Database.Converters;
using Behind.Operator.Domain;
using Behind.Operator.WebApi;
using Microsoft.EntityFrameworkCore;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorReportTests
{
    [Fact]
    public async Task ReportsUseProtectedSnapshotsAndPinnedDefinitions()
    {
        await using var database = await OperatorManualExecutionHttpTests.TestDatabase.Create();
        await ExerciseReports(database.Context);
    }

    internal static async Task ExerciseReports(OperatorTestContext context)
    {
        var executor = new OperatorManualExecutionHttpTests.EchoExecutor();
        var entities = new OperatorEntityCommands(context, context.RunStorage);
        var node = new OperatorEntityDocument(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Original node",
            new OperatorNodeDefinition(executor.Capability.Reference));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Save(node, 0));
        var nodeId = Guid.NewGuid();
        var map = new OperatorGraphMap(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Report graph",
            [new OperatorMappedNode(nodeId, node.Id.Key,
                ImmutableDictionary<string, OperatorInput>.Empty, None)],
            [], [], [], [], [], [], OperatorErrorPolicy.Stop, None);
        Assert.IsType<VersionedSaveResult.Saved>(await new OperatorGraphCommands(context, context.ModuleFiles)
            .Save(new OperatorGraphMapDocument(map), 0));
        var graph = map.Materialize(new Dictionary<Guid, OperatorEntityDocument> { [node.Id.Key] = node })
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        var runId = new VersionedKey<Guid>(Guid.NewGuid(), 1);
        var initial = OperatorRun.Start(runId, graph,
                new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "report-test", DateTimeOffset.UtcNow))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value)
            with { EntityRevisions = [node.Id] };
        var commands = new OperatorRunCommands(context, context.RunStorage, context.ModuleFiles);
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(initial, 0));
        var running = initial.Advance().Bind(value => value.Advance())
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        var outcome = new OperatorNodeOutcome(nodeId, OperatorStage.Execution, OperatorNodeStatus.Succeeded,
            ImmutableDictionary<string, OperatorValue>.Empty.Add("result", new OperatorText("protected-output")), None);
        var finished = running.Record(outcome).Bind(value => value.Complete(None))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value)
            with { Id = runId with { Version = 2 } };
        Assert.IsType<VersionedSaveResult.Saved>(await commands.Save(finished, 1));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Save(node with
        {
            Id = node.Id with { Version = 2 }, Name = "Changed node"
        }, 1));
        Assert.IsType<VersionedSaveResult.Saved>(await entities.Activate(node.Id with { Version = 2 }));

        context.ChangeTracker.Clear();

        var reports = new OperatorReportManagement(context, context.RunStorage, new ModuleCreationOrder(context));
        var list = await reports.List(1, 10, CancellationToken.None);
        Assert.Contains(list.Reports.Items, item => item.Id == runId.Key && item.Version == 2);
        var report = await reports.Get(runId.Key, CancellationToken.None);
        Assert.NotNull(report);
        Assert.Equal("Original node", report.Root.Graph.GetProperty("nodes")[0].GetProperty("name").GetString());
        var result = Assert.Single(report.Root.Run.Outcomes);
        Assert.Equal("protected-output", result.Outputs.GetProperty("result").GetProperty("value").GetString());
        Assert.DoesNotContain("protected-output", (await context.OperatorRuns.OfVersion(finished.Id).SingleAsync()).State);
        Assert.Equal("null", report.Root.Run.Classification.GetRawText());
        Assert.Empty(report.Children);
    }
}
