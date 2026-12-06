using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Storage;
using Behind.Core.Database;
using Behind.Core.Database.Commands;
using Behind.Core.Database.Queries;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using Behind.Operator.WebApi;
using Behind.Tests.Helpers;
using Behind.Web.Database.Postgres;
using Behind.Web.Database.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.PostgreSql;

namespace Behind.Tests.Operator;

public sealed class OperatorFileListTests
{
    [Fact]
    public async Task ListsOnlyFilesForLiveExecutionParentsOnSqlite()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new OperatorTestContext(
            new DbContextOptionsBuilder<OperatorTestContext>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();
        await Exercise(context);
    }

    [Fact]
    public async Task ListsRealFilesInFlattenedSqliteTransaction()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new WebContextSqlite(
            new DbContextOptionsBuilder<WebContextSqlite>().UseSqlite(connection).Options,
            OperatorWebApiTests.WebModules());
        await context.Database.EnsureCreatedAsync();
        await ExerciseFlattened(context, context);
    }

    internal static async Task ExerciseFlattened(AbstractCoreContext database, IOperatorContext context)
    {
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Files",
            [], [], [], [], OperatorErrorPolicy.Stop, None);
        Assert.IsType<VersionedSaveResult.Saved>(await new OperatorGraphCommands(context, new FakeModuleFiles())
            .Save(OperatorGraphMapTestHelper.Map(graph), 0));
        var root = Path.Combine(Path.GetTempPath(), $"behind-operator-files-{Guid.NewGuid():N}");
        try
        {
            var store = new DirectoryContentStore(root);
            IModuleFiles files = new ModuleFiles(database, new VfsCommands(database, store), new VfsQueries(database, store));
            var executor = new OperatorFileListExecutor(true, OperatorStage.DataCollection, context, files,
                new OperatorBuiltInNodeConfiguration());
            var runId = new VersionedKey<Guid>(Guid.NewGuid(), 1);
            var scope = new OperatorExecutionScopeIdentity(graph.Id, runId, runId);
            var runContext = new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "files", DateTimeOffset.UtcNow);

            await using (var transaction = await database.Database.BeginTransactionAsync())
            {
                var file = await Add(files, OperatorFileListExecutor.GraphFileType, graph.Id.Key, "pending.txt");
                Assert.Equal(new OperatorText(file.ToString("D")), Item(await Execute(executor, runContext, scope)).Values["id"]);
                var info = new OperatorFileMetadataExecutor(true, false, OperatorStage.Execution, context, files,
                    new OperatorBuiltInNodeConfiguration());
                var exists = new OperatorFileMetadataExecutor(true, true, OperatorStage.Execution, context, files,
                    new OperatorBuiltInNodeConfiguration());
                Assert.Equal(new OperatorText("pending.txt"), Assert.IsType<OperatorObject>(
                    (await Execute(info, runContext, scope, FileInput(file)))["result"]).Values["name"]);
                Assert.Equal(new OperatorBoolean(true), (await Execute(exists, runContext, scope, FileInput(file)))["result"]);
                var read = new OperatorFileReadExecutor(true, OperatorStage.Execution, context, files,
                    new OperatorBuiltInNodeConfiguration { MaximumTextCharacters = 28 });
                var content = await Execute(read, runContext, scope, FileInput(file));
                Assert.Equal(new OperatorText("AQI="), content["result"]);
                Assert.Equal(new OperatorText("application/octet-stream"), content["contentType"]);
                var hash = OperatorBuiltInNodeExecutors.CreateAll()
                    .Single(item => item.Capability.Reference.Key == "operator.transform.hash-base64.execution");
                var hashInput = ImmutableDictionary<string, OperatorValue>.Empty.Add("value", content["result"]);
                Assert.Equal(new OperatorText(Convert.ToHexString(SHA256.HashData([1, 2])).ToLowerInvariant()),
                    (await Execute(hash, runContext, scope, hashInput))["result"]);
                var contentKey = $"{OperatorFileListExecutor.GraphFileType}/{graph.Id.Key:D}/{file:D}";
                await store.Delete(contentKey);
                Assert.Equal(new OperatorBoolean(true), (await Execute(exists, runContext, scope, FileInput(file)))["result"]);
                var missing = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(read, runContext, scope, FileInput(file)));
                Assert.Equal("operator.files.unavailable", missing.Code);
                var textRead = new OperatorFileReadExecutor(true, OperatorStage.Execution, context, files,
                    new OperatorBuiltInNodeConfiguration { MaximumTextCharacters = 28 }, true);
                missing = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                    Execute(textRead, runContext, scope, FileInput(file)));
                Assert.Equal("operator.files.unavailable", missing.Code);
                await store.Write(contentKey, [0xef, 0xbb, 0xbf, 0x61, 0xc3, 0xa9]);
                Assert.Equal(new OperatorText("aé"), (await Execute(textRead, runContext, scope, FileInput(file)))["result"]);
                await store.Write(contentKey, [0xef, 0xbb, 0xbf]);
                Assert.Equal(new OperatorText(""), (await Execute(textRead, runContext, scope, FileInput(file)))["result"]);
                await store.Write(contentKey, [0xc3, 0x28]);
                var invalid = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                    Execute(textRead, runContext, scope, FileInput(file)));
                Assert.Equal("operator.files.encoding", invalid.Code);
                await store.Write(contentKey, Encoding.UTF8.GetBytes("1234"));
                Assert.Equal(new OperatorText("1234"), (await Execute(textRead, runContext, scope, FileInput(file)))["result"]);
                await store.Write(contentKey, Encoding.UTF8.GetBytes("12345"));
                var outputLimit = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                    Execute(textRead, runContext, scope, FileInput(file)));
                Assert.Equal("operator.resource.limit", outputLimit.Code);
                await store.Write(contentKey, new byte[29]);
                var inputLimit = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                    Execute(textRead, runContext, scope, FileInput(file)));
                Assert.Equal("operator.resource.limit", inputLimit.Code);
                var multibyteRead = new OperatorFileReadExecutor(true, OperatorStage.Execution, context, files,
                    new OperatorBuiltInNodeConfiguration { MaximumTextCharacters = 52 }, true);
                await store.Write(contentKey, Encoding.UTF8.GetBytes(new string('é', 26)));
                Assert.Equal(new OperatorText(new string('é', 26)),
                    (await Execute(multibyteRead, runContext, scope, FileInput(file)))["result"]);
                await store.Write(contentKey, Encoding.UTF8.GetBytes(new string('é', 26) + "a"));
                inputLimit = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                    Execute(multibyteRead, runContext, scope, FileInput(file)));
                Assert.Equal("operator.resource.limit", inputLimit.Code);
                await store.Write(contentKey, new byte[22]);
                var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(read, runContext, scope, FileInput(file)));
                Assert.Equal("operator.resource.limit", error.Code);
                await transaction.RollbackAsync();
            }
            database.ChangeTracker.Clear();
            var result = await Execute(executor, runContext, scope);
            Assert.Equal(new OperatorNumber(0), result["total"]);
            Assert.Empty(Assert.IsType<OperatorList>(result["result"]).Values);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    internal static async Task Exercise(OperatorTestContext context)
    {
        var files = new FakeModuleFiles();
        var settings = new OperatorBuiltInNodeConfiguration { MaximumFileEntriesPerPage = 1 };
        var graphList = new OperatorFileListExecutor(true, OperatorStage.DataCollection, context, files, settings);
        var jobList = new OperatorFileListExecutor(false, OperatorStage.Execution, context, files, settings);
        var graphListExecution = new OperatorFileListExecutor(true, OperatorStage.Execution, context, files, settings);
        var jobListCollection = new OperatorFileListExecutor(false, OperatorStage.DataCollection, context, files, settings);
        var executors = new[] { graphList, jobList, graphListExecution, jobListCollection };
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Files",
            executors.Select(executor => new OperatorNode(Guid.NewGuid(), "Files", executor.Capability.Reference,
                ImmutableDictionary<string, OperatorInput>.Empty, None)).ToImmutableArray(),
            [], [], [], OperatorErrorPolicy.Stop, None);
        Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(context, graph, [], 0));
        var run = OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph,
                new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "files", DateTimeOffset.UtcNow))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        var runs = new OperatorRunCommands(context, context.RunStorage, context.ModuleFiles);
        Assert.IsType<VersionedSaveResult.Saved>(await runs.Save(run, 0));
        var graphFile = await Add(files, OperatorFileListExecutor.GraphFileType, graph.Id.Key, "a.txt");
        await Add(files, OperatorFileListExecutor.GraphFileType, Guid.NewGuid(), "other.txt");
        var jobFile = await Add(files, OperatorFileListExecutor.RunFileType, run.Id.Key, "job.bin");
        await Add(files, OperatorFileListExecutor.RunFileType, Guid.NewGuid(), "other.bin");
        var scope = new OperatorExecutionScopeIdentity(graph.Id, new VersionedKey<Guid>(Guid.NewGuid(), 1), run.Id);

        var authorization = Substitute.For<IOperatorExecutionAuthorization>();
        authorization.ValidateAsync(Arg.Any<OperatorCapability>(), Arg.Any<OperatorRunContext>(), Arg.Any<CancellationToken>())
            .Returns(new ValueTask<Validation<ValueTuple>>(Valid(default(ValueTuple))));
        var engine = new OperatorExecutionEngine(executors, authorization,
            NullLogger<OperatorExecutionEngine>.Instance);
        var executed = (await engine.ExecuteAsync(run.Id, graph, [], run.Context,
                ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Web))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        Assert.True(executed.Run.Status == OperatorRunStatus.Succeeded,
            executed.Run.Diagnostic.Match(() => "No diagnostic", value => $"{value.Code}: {value.Reason}"));
        foreach (var node in graph.Nodes)
        {
            var outcome = Assert.Single(executed.Run.Outcomes, outcome => outcome.NodeId == node.Id);
            var expected = node.Capability == graphList.Capability.Reference || node.Capability == graphListExecution.Capability.Reference
                ? graphFile : jobFile;
            Assert.Equal(new OperatorText(expected.ToString("D")), Item(outcome.Outputs).Values["id"]);
        }

        var readExecutors = new[]
        {
            new OperatorFileReadExecutor(true, OperatorStage.DataCollection, context, files, settings),
            new OperatorFileReadExecutor(true, OperatorStage.Execution, context, files, settings),
            new OperatorFileReadExecutor(false, OperatorStage.DataCollection, context, files, settings),
            new OperatorFileReadExecutor(false, OperatorStage.Execution, context, files, settings)
        };
        var textGraphRead = new OperatorFileReadExecutor(true, OperatorStage.DataCollection, context, files, settings, true);
        var textJobRead = new OperatorFileReadExecutor(false, OperatorStage.DataCollection, context, files, settings, true);
        var readGraph = graph with
        {
            Nodes = readExecutors.Select((executor, index) => new OperatorNode(Guid.NewGuid(), "Read file",
                executor.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("id", new OperatorLiteralInput(new OperatorText((index < 2 ? graphFile : jobFile).ToString("D")))),
                None)).ToImmutableArray()
        };
        var readEngine = new OperatorExecutionEngine(readExecutors, authorization, NullLogger<OperatorExecutionEngine>.Instance);
        var readResult = (await readEngine.ExecuteAsync(run.Id, readGraph, [], run.Context,
                ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Web))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        Assert.True(readResult.Run.Status == OperatorRunStatus.Succeeded,
            readResult.Run.Diagnostic.Match(() => "No diagnostic", value => $"{value.Code}: {value.Reason}"));
        Assert.Equal(4, readResult.Run.Outcomes.Length);
        Assert.All(readResult.Run.Outcomes, outcome =>
        {
            Assert.Equal(new OperatorText("AQI="), outcome.Outputs["result"]);
            Assert.Equal(new OperatorText("application/octet-stream"), outcome.Outputs["contentType"]);
        });
        foreach (var executionStage in new[] { false, true })
        {
            var suffix = executionStage ? ".execution" : "";
            var builtIns = OperatorArchiveNodeExecutors.CreateAll(settings);
            var append = builtIns.Single(item => item.Capability.Reference.Key == "operator.transform.append-archive-entry" + suffix);
            var compress = builtIns.Single(item => item.Capability.Reference.Key == "operator.transform.compress-zip" + suffix);
            var decompress = builtIns.Single(item => item.Capability.Reference.Key == "operator.transform.decompress-zip" + suffix);
            var select = builtIns.Single(item => item.Capability.Reference.Key == "operator.transform.select-archive-entry" + suffix);
            var read = readExecutors[executionStage ? 1 : 0];
            var readId = Guid.NewGuid();
            var appendId = Guid.NewGuid();
            var compressId = Guid.NewGuid();
            var archiveGraph = graph with
            {
                Nodes =
                [
                    new OperatorNode(readId, "Read", read.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                        .Add("id", new OperatorLiteralInput(new OperatorText(graphFile.ToString("D")))), None),
                    new OperatorNode(appendId, "Add entry", append.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                        .Add("name", new OperatorLiteralInput(new OperatorText("a.bin")))
                        .Add("data", new OperatorOutputInput(readId, "result")), None),
                    new OperatorNode(compressId, "Compress", compress.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                        .Add("value", new OperatorOutputInput(appendId, "result")), None)
                ]
            };
            var archiveEngine = new OperatorExecutionEngine([read, append, compress], authorization,
                NullLogger<OperatorExecutionEngine>.Instance);
            var archived = (await archiveEngine.ExecuteAsync(run.Id, archiveGraph, [], run.Context,
                    ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Web))
                .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
            Assert.True(archived.Run.Status == OperatorRunStatus.Succeeded,
                archived.Run.Diagnostic.Match(() => "No diagnostic", value => $"{value.Code}: {value.Reason}"));
            var archive = Assert.Single(archived.Run.Outcomes, item => item.NodeId == compressId).Outputs["result"];
            var entries = (await Execute(decompress, run.Context, scope,
                ImmutableDictionary<string, OperatorValue>.Empty.Add("value", archive)))["result"];
            var selected = await Execute(select, run.Context, scope, ImmutableDictionary<string, OperatorValue>.Empty
                .Add("value", entries).Add("name", new OperatorText("a.bin")));
            Assert.Equal(new OperatorText("AQI="), selected["result"]);
        }
        foreach (var executionStage in new[] { false, true })
        {
            var suffix = executionStage ? ".execution" : "";
            var selectors = OperatorCollectionNodeExecutors.CreateAll(settings);
            var find = selectors.Single(item => item.Capability.Reference.Key == "operator.transform.find-record" + suffix);
            var field = selectors.Single(item => item.Capability.Reference.Key == "operator.transform.object-field" + suffix);
            var list = executionStage ? graphListExecution : graphList;
            var read = readExecutors[executionStage ? 1 : 0];
            var listId = Guid.NewGuid();
            var findId = Guid.NewGuid();
            var fieldId = Guid.NewGuid();
            var readId = Guid.NewGuid();
            var selectedGraph = graph with
            {
                Nodes =
                [
                    new OperatorNode(listId, "List", list.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty, None),
                    new OperatorNode(findId, "Find", find.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                        .Add("value", new OperatorOutputInput(listId, "result"))
                        .Add("field", new OperatorLiteralInput(new OperatorText("name")))
                        .Add("match", new OperatorLiteralInput(new OperatorText("a.txt"))), None),
                    new OperatorNode(fieldId, "Id", field.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                        .Add("value", new OperatorOutputInput(findId, "object"))
                        .Add("field", new OperatorLiteralInput(new OperatorText("id"))), None),
                    new OperatorNode(readId, "Read", read.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                        .Add("id", new OperatorOutputInput(fieldId, "text")), None)
                ]
            };
            var selectionEngine = new OperatorExecutionEngine([list, find, field, read], authorization,
                NullLogger<OperatorExecutionEngine>.Instance);
            var selection = (await selectionEngine.ExecuteAsync(run.Id, selectedGraph, [], run.Context,
                    ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Web))
                .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
            Assert.True(selection.Run.Status == OperatorRunStatus.Succeeded,
                selection.Run.Diagnostic.Match(() => "No diagnostic", value => $"{value.Code}: {value.Reason}"));
            Assert.Equal(new OperatorText("AQI="),
                Assert.Single(selection.Run.Outcomes, item => item.NodeId == readId).Outputs["result"]);
        }
        var metadataExecutors = new[]
        {
            new OperatorFileMetadataExecutor(true, false, OperatorStage.DataCollection, context, files, settings),
            new OperatorFileMetadataExecutor(true, false, OperatorStage.Execution, context, files, settings),
            new OperatorFileMetadataExecutor(false, false, OperatorStage.DataCollection, context, files, settings),
            new OperatorFileMetadataExecutor(false, false, OperatorStage.Execution, context, files, settings),
            new OperatorFileMetadataExecutor(true, true, OperatorStage.DataCollection, context, files, settings),
            new OperatorFileMetadataExecutor(true, true, OperatorStage.Execution, context, files, settings),
            new OperatorFileMetadataExecutor(false, true, OperatorStage.DataCollection, context, files, settings),
            new OperatorFileMetadataExecutor(false, true, OperatorStage.Execution, context, files, settings)
        };
        var metadataGraph = graph with
        {
            Nodes = metadataExecutors.Select((executor, index) => new OperatorNode(Guid.NewGuid(), "File metadata",
                executor.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("id", new OperatorLiteralInput(new OperatorText((index % 4 < 2 ? graphFile : jobFile).ToString("D")))),
                None)).ToImmutableArray()
        };
        var metadataEngine = new OperatorExecutionEngine(metadataExecutors, authorization, NullLogger<OperatorExecutionEngine>.Instance);
        var metadataResult = (await metadataEngine.ExecuteAsync(run.Id, metadataGraph, [], run.Context,
                ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Web))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        Assert.True(metadataResult.Run.Status == OperatorRunStatus.Succeeded,
            metadataResult.Run.Diagnostic.Match(() => "No diagnostic", value => $"{value.Code}: {value.Reason}"));
        Assert.Equal(8, metadataResult.Run.Outcomes.Length);
        foreach (var node in metadataGraph.Nodes)
        {
            var outcome = Assert.Single(metadataResult.Run.Outcomes, outcome => outcome.NodeId == node.Id);
            if (node.Capability.Key.Contains(".exists-", StringComparison.Ordinal))
            {
                Assert.Equal(new OperatorBoolean(true), outcome.Outputs["result"]);
            }
            else
            {
                var expected = node.Capability.Key.Contains("-graph", StringComparison.Ordinal) ? graphFile : jobFile;
                Assert.Equal(new OperatorText(expected.ToString("D")),
                    Assert.IsType<OperatorObject>(outcome.Outputs["result"]).Values["id"]);
            }
        }
        Assert.All(metadataExecutors, executor =>
            Assert.Contains(OperatorModule.ReadGrant, executor.Capability.RequiredPermissions));
        authorization.ValidateAsync(Arg.Any<OperatorCapability>(), Arg.Any<OperatorRunContext>(), Arg.Any<CancellationToken>())
            .Returns(new ValueTask<Validation<ValueTuple>>(Invalid<ValueTuple>(Error("denied"))));
        var denied = (await metadataEngine.ExecuteAsync(run.Id, metadataGraph, [], run.Context,
                ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Web))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        Assert.Equal(OperatorRunStatus.Failed, denied.Run.Status);
        Assert.Empty(denied.Run.Outcomes);
        Assert.Equal("operator.authorization.denied",
            denied.Run.Diagnostic.Match(() => throw new InvalidOperationException(), diagnostic => diagnostic.Code));
        Assert.Equal(new OperatorBoolean(false), (await Execute(metadataExecutors[4], run.Context, scope,
            FileInput(jobFile)))["result"]);
        Assert.Equal(new OperatorBoolean(false), (await Execute(metadataExecutors[4], run.Context, scope,
            FileInput(Guid.NewGuid())))["result"]);
        var metadataError = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute(metadataExecutors[0], run.Context, scope, FileInput(jobFile)));
        Assert.Equal("operator.files.unavailable", metadataError.Code);
        metadataError = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute(metadataExecutors[4], run.Context, scope,
                ImmutableDictionary<string, OperatorValue>.Empty.Add("id", new OperatorText("invalid"))));
        Assert.Equal("operator.files.id", metadataError.Code);
        metadataError = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute(metadataExecutors[4], run.Context, None, FileInput(graphFile)));
        Assert.Equal("operator.files.scope", metadataError.Code);
        var limitedMetadata = new OperatorFileMetadataExecutor(true, false, OperatorStage.Execution, context, files,
            settings with { MaximumTextCharacters = 1 });
        metadataError = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute(limitedMetadata, run.Context, scope, FileInput(graphFile)));
        Assert.Equal("operator.resource.limit", metadataError.Code);
        var readError = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(readExecutors[0], run.Context, scope,
            FileInput(jobFile)));
        Assert.Equal("operator.files.unavailable", readError.Code);
        readError = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(readExecutors[0], run.Context, scope,
            ImmutableDictionary<string, OperatorValue>.Empty.Add("id", new OperatorText("not-a-guid"))));
        Assert.Equal("operator.files.id", readError.Code);
        readError = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(readExecutors[0], run.Context, None,
            FileInput(graphFile)));
        Assert.Equal("operator.files.scope", readError.Code);
        var smallRead = new OperatorFileReadExecutor(true, OperatorStage.Execution, context, files,
            settings with { MaximumTextCharacters = 1 });
        readError = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(smallRead, run.Context, scope,
            FileInput(graphFile)));
        Assert.Equal("operator.resource.limit", readError.Code);
        var shortOutput = new OperatorFileReadExecutor(true, OperatorStage.Execution, context, files,
            settings with { MaximumTextCharacters = 27 });
        readError = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(shortOutput, run.Context, scope,
            FileInput(graphFile)));
        Assert.Equal("operator.resource.limit", readError.Code);

        var graphResult = await Execute(graphList, run.Context, scope);
        Assert.Equal(new OperatorNumber(1), graphResult["total"]);
        Assert.Equal(new OperatorText(graphFile.ToString("D")), Item(graphResult).Values["id"]);
        var jobResult = await Execute(jobList, run.Context, scope);
        Assert.Equal(new OperatorText(jobFile.ToString("D")), Item(jobResult).Values["id"]);
        Assert.Equal(new OperatorText("job.bin"), Item(jobResult).Values["name"]);
        var empty = await Execute(graphList, run.Context, scope,
            ImmutableDictionary<string, OperatorValue>.Empty.Add("page", new OperatorNumber(2)));
        Assert.Empty(Assert.IsType<OperatorList>(empty["result"]).Values);
        Assert.Equal(new OperatorNumber(1), empty["total"]);

        var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(graphList, run.Context, None));
        Assert.Equal("operator.files.scope", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(graphList, run.Context, scope,
            ImmutableDictionary<string, OperatorValue>.Empty.Add("pageSize", new OperatorNumber(2))));
        Assert.Equal("operator.files.page", error.Code);
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(graphList, run.Context,
            scope with { GraphId = new VersionedKey<Guid>(Guid.NewGuid(), 1) }));
        Assert.Equal("operator.files.unavailable", error.Code);
        var largerPage = new OperatorFileListExecutor(true, OperatorStage.DataCollection, context, files,
            settings with { MaximumFileEntriesPerPage = 2 });
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(largerPage, run.Context, scope,
            ImmutableDictionary<string, OperatorValue>.Empty.Add("page", new OperatorNumber(int.MaxValue))));
        Assert.Equal("operator.files.page", error.Code);
        var limitedText = new OperatorFileListExecutor(true, OperatorStage.DataCollection, context, files,
            settings with { MaximumTextCharacters = 1 });
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(limitedText, run.Context, scope));
        Assert.Equal("operator.resource.limit", error.Code);

        var graphs = new OperatorGraphCommands(context, context.ModuleFiles);
        Assert.True(await graphs.Delete(graph.Id.Key));
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(graphList, run.Context, scope));
        Assert.Equal("operator.files.unavailable", error.Code);
        readError = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(readExecutors[0], run.Context, scope,
            FileInput(graphFile)));
        Assert.Equal("operator.files.unavailable", readError.Code);
        readError = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(textGraphRead, run.Context, scope,
            FileInput(graphFile)));
        Assert.Equal("operator.files.unavailable", readError.Code);
        metadataError = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute(metadataExecutors[4], run.Context, scope, FileInput(graphFile)));
        Assert.Equal("operator.files.unavailable", metadataError.Code);
        Assert.True(await graphs.Restore(graph.Id.Key));
        Assert.Equal(new OperatorText(graphFile.ToString("D")), Item(await Execute(graphList, run.Context, scope)).Values["id"]);
        Assert.True(await runs.Delete(run.Id.Key));
        error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(jobList, run.Context, scope));
        Assert.Equal("operator.files.unavailable", error.Code);
        readError = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(readExecutors[2], run.Context, scope,
            FileInput(jobFile)));
        Assert.Equal("operator.files.unavailable", readError.Code);
        readError = await Assert.ThrowsAsync<OperatorExecutionException>(() => Execute(textJobRead, run.Context, scope,
            FileInput(jobFile)));
        Assert.Equal("operator.files.unavailable", readError.Code);
        metadataError = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute(metadataExecutors[6], run.Context, scope, FileInput(jobFile)));
        Assert.Equal("operator.files.unavailable", metadataError.Code);
        Assert.True(await runs.Restore(run.Id.Key));
        Assert.Equal(new OperatorText(jobFile.ToString("D")), Item(await Execute(jobList, run.Context, scope)).Values["id"]);

        var textBytes = new byte[] { 0xef, 0xbb, 0xbf }.Concat(Encoding.UTF8.GetBytes("aé\n")).ToArray();
        var graphText = await Add(files, OperatorFileListExecutor.GraphFileType, graph.Id.Key, "text.txt", textBytes);
        var jobText = await Add(files, OperatorFileListExecutor.RunFileType, run.Id.Key, "text.txt", textBytes);
        var textExecutors = new[]
        {
            new OperatorFileReadExecutor(true, OperatorStage.DataCollection, context, files, settings, true),
            new OperatorFileReadExecutor(true, OperatorStage.Execution, context, files, settings, true),
            new OperatorFileReadExecutor(false, OperatorStage.DataCollection, context, files, settings, true),
            new OperatorFileReadExecutor(false, OperatorStage.Execution, context, files, settings, true)
        };
        var textGraph = graph with
        {
            Nodes = textExecutors.Select((executor, index) => new OperatorNode(Guid.NewGuid(), "Read text",
                executor.Capability.Reference, ImmutableDictionary<string, OperatorInput>.Empty
                    .Add("id", new OperatorLiteralInput(new OperatorText((index < 2 ? graphText : jobText).ToString("D")))),
                None)).ToImmutableArray()
        };
        var textEngine = new OperatorExecutionEngine(textExecutors, authorization, NullLogger<OperatorExecutionEngine>.Instance);
        authorization.ValidateAsync(Arg.Any<OperatorCapability>(), Arg.Any<OperatorRunContext>(), Arg.Any<CancellationToken>())
            .Returns(new ValueTask<Validation<ValueTuple>>(Valid(default(ValueTuple))));
        var textResult = (await textEngine.ExecuteAsync(run.Id, textGraph, [], run.Context,
                ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Web))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        Assert.Equal(OperatorRunStatus.Succeeded, textResult.Run.Status);
        Assert.Equal(4, textResult.Run.Outcomes.Length);
        Assert.All(textResult.Run.Outcomes, outcome =>
        {
            Assert.Equal(new OperatorText("aé\n"), outcome.Outputs["result"]);
            Assert.Equal(new OperatorText("application/octet-stream"), outcome.Outputs["contentType"]);
        });
        Assert.All(textExecutors, executor =>
            Assert.Contains(OperatorModule.ReadGrant, executor.Capability.RequiredPermissions));
        authorization.ValidateAsync(Arg.Any<OperatorCapability>(), Arg.Any<OperatorRunContext>(), Arg.Any<CancellationToken>())
            .Returns(new ValueTask<Validation<ValueTuple>>(Invalid<ValueTuple>(Error("denied"))));
        var textDenied = (await textEngine.ExecuteAsync(run.Id, textGraph, [], run.Context,
                ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Web))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        Assert.Equal(OperatorRunStatus.Failed, textDenied.Run.Status);
        Assert.Empty(textDenied.Run.Outcomes);
        var textError = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute(textExecutors[0], run.Context, scope, FileInput(jobText)));
        Assert.Equal("operator.files.unavailable", textError.Code);
        textError = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
            Execute(textExecutors[0], run.Context, None, FileInput(graphText)));
        Assert.Equal("operator.files.scope", textError.Code);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Execute(textExecutors[0], run.Context, scope, FileInput(graphText), cancellation.Token));
    }

    private static OperatorObject Item(ImmutableDictionary<string, OperatorValue> result) =>
        Assert.IsType<OperatorObject>(Assert.Single(Assert.IsType<OperatorList>(result["result"]).Values));

    private static ImmutableDictionary<string, OperatorValue> FileInput(Guid id) =>
        ImmutableDictionary<string, OperatorValue>.Empty.Add("id", new OperatorText(id.ToString("D")));

    private static async Task<Guid> Add(IModuleFiles files, string type, Guid parent, string name, byte[]? content = null)
    {
        var id = await files.Add(new IModuleFiles.Upload(type, name, "application/octet-stream", content ?? [1, 2]));
        await files.Attach(type, parent, [id]);
        return id;
    }

    private static async Task<ImmutableDictionary<string, OperatorValue>> Execute(
        IOperatorNodeExecutor executor, OperatorRunContext context, Option<OperatorExecutionScopeIdentity> scope,
        ImmutableDictionary<string, OperatorValue>? inputs = null, CancellationToken cancellationToken = default)
    {
        var id = Guid.NewGuid();
        var execution = new OperatorNodeExecution(new OperatorNodeAddress([], id),
            new OperatorExecutionNode(id, "test", executor.Capability.Reference), context,
            inputs ?? ImmutableDictionary<string, OperatorValue>.Empty, "test") { ScopeIdentity = scope };
        return (await executor.ExecuteAsync(execution, cancellationToken))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
    }
}

[Trait("Category", "Integration")]
public sealed class OperatorFileListPostgresIntegrationTests
{
    [Fact]
    public async Task ListsOnlyFilesForLiveExecutionParentsOnPostgres()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "operator-file-list").Build();
        await postgres.StartAsync();
        await using var context = new OperatorTestContext(
            new DbContextOptionsBuilder<OperatorTestContext>().UseNpgsql(postgres.GetConnectionString()).Options);
        await context.Database.EnsureCreatedAsync();
        await OperatorFileListTests.Exercise(context);
    }

    [Fact]
    public async Task ListsRealFilesInFlattenedPostgresTransaction()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "operator-file-list-flat").Build();
        await postgres.StartAsync();
        await using var context = new WebContextPostgres(
            new DbContextOptionsBuilder<WebContextPostgres>().UseNpgsql(postgres.GetConnectionString()).Options,
            OperatorWebApiTests.WebModules());
        await context.Database.EnsureCreatedAsync();
        await OperatorFileListTests.ExerciseFlattened(context, context);
    }
}
