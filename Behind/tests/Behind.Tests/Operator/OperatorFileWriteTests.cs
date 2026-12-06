using System.Collections.Immutable;
using System.Data;
using System.Text;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Storage;
using Behind.Core.Database.Commands;
using Behind.Core.Database.Queries;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Domain;
using Behind.Operator.WebApi;
using Microsoft.AspNetCore.Builder;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.PostgreSql;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorFileWriteTests
{
    [Fact]
    public async Task HostRegistersAllWriteCapabilities()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddOperator();
        builder.Services.AddSingleton(Substitute.For<IOperatorContext>());
        builder.Services.AddSingleton(Substitute.For<IModuleFiles>());
        await using var app = builder.Build();
        await using var scope = app.Services.CreateAsyncScope();
        var capabilities = scope.ServiceProvider.GetServices<IOperatorNodeExecutor>()
            .Select(executor => executor.Capability).ToArray();
        foreach (var key in new[] { "write-graph", "write-job", "write-text-graph", "write-text-job" })
        {
            var capability = Assert.Single(capabilities, item => item.Reference.Key == $"operator.files.{key}");
            Assert.True(capability.HasSideEffects);
            Assert.Contains(OperatorModule.WriteGrant, capability.RequiredPermissions);
        }
    }

    [Fact]
    public async Task HostRegistersDeleteCapabilities()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddOperator();
        builder.Services.AddSingleton(Substitute.For<IOperatorContext>());
        builder.Services.AddSingleton(Substitute.For<IModuleFiles>());
        await using var app = builder.Build();
        await using var scope = app.Services.CreateAsyncScope();
        var capabilities = scope.ServiceProvider.GetServices<IOperatorNodeExecutor>()
            .Select(executor => executor.Capability).ToArray();
        foreach (var key in new[] { "operator.files.delete-graph", "operator.files.delete-job" })
        {
            var capability = Assert.Single(capabilities, item => item.Reference.Key == key);
            Assert.Equal(OperatorStage.Execution, capability.Stage);
            Assert.True(capability.HasSideEffects);
            Assert.Equal(OperatorRetrySafety.Never, capability.RetrySafety);
            Assert.Contains(OperatorModule.ReadGrant, capability.RequiredPermissions);
            Assert.Contains(OperatorModule.WriteGrant, capability.RequiredPermissions);
            Assert.Contains(OperatorModule.DeleteGrant, capability.RequiredPermissions);
            Assert.Equal(new OperatorPort("id", OperatorDataType.Text, true), Assert.Single(capability.Inputs));
            Assert.Equal(new OperatorPort("result", OperatorDataType.Boolean, true), Assert.Single(capability.Outputs));
        }
    }

    [Fact]
    public async Task WritesAreScopedBoundedAndTransactionalOnSqlite()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var context = new OperatorTestContext(
            new DbContextOptionsBuilder<OperatorTestContext>().UseSqlite(connection).Options);
        await context.Database.EnsureCreatedAsync();
        await Exercise(context);
    }

    internal static async Task Exercise(OperatorTestContext context)
    {
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Files",
            [], [], [], [], OperatorErrorPolicy.Stop, None);
        var graphRecord = new OperatorGraphRecord(OperatorGraphMapTestHelper.Map(graph));
        context.OperatorGraphs.Add(graphRecord);
        context.Entry(graphRecord).StampVersionedKey(graph.Id.Key, graph.Id.Version);
        var runContext = new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.Manual, "files", DateTimeOffset.UtcNow);
        var run = OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph, runContext)
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        var runRecord = new OperatorRunRecord(context.RunStorage.Protect(run));
        context.OperatorRuns.Add(runRecord);
        var runEntry = context.Entry(runRecord);
        runEntry.StampVersionedKey(run.Id.Key, run.Id.Version);
        runEntry.Property("GraphKey").CurrentValue = graph.Id.Key;
        runEntry.Property("GraphVersion").CurrentValue = graph.Id.Version;
        await context.SaveChangesAsync();

        var root = Path.Combine(Path.GetTempPath(), $"behind-operator-write-{Guid.NewGuid():N}");
        try
        {
            var store = new DirectoryContentStore(root);
            IModuleFiles files = new ModuleFiles(context, new VfsCommands(context, store), new VfsQueries(context, store));
            var settings = new OperatorBuiltInNodeConfiguration { MaximumTextCharacters = 100 };
            var scope = new OperatorExecutionScopeIdentity(graph.Id, run.Id, run.Id);
            var binary = new OperatorFileWriteExecutor(true, false, context, files, settings);
            var text = new OperatorFileWriteExecutor(false, true, context, files, settings);
            Assert.True(binary.Capability.HasSideEffects);
            Assert.Equal(OperatorRetrySafety.Never, binary.Capability.RetrySafety);
            Assert.Contains(OperatorModule.WriteGrant, binary.Capability.RequiredPermissions);
            Assert.Equal(OperatorStage.Execution, binary.Capability.Stage);

            var graphId = await Write(binary, scope, runContext, "../image.bin", "application/octet-stream", "AQID");
            var graphContent = await files.OpenScoped(OperatorFileListExecutor.GraphFileType, graph.Id.Key, graphId);
            Assert.Equal(new byte[] { 1, 2, 3 }, graphContent.Match(() => [], value => value.Bytes));
            var metadata = await files.GetScoped(OperatorFileListExecutor.GraphFileType, graph.Id.Key, graphId);
            Assert.Equal("image.bin", metadata.Match(() => "", value => value.FileName));
            Assert.Equal(None, await files.OpenScoped(OperatorFileListExecutor.RunFileType, run.Id.Key, graphId));

            var childScope = scope with { RunId = new VersionedKey<Guid>(Guid.NewGuid(), 1) };
            var jobId = await Write(text, childScope, runContext, "message.txt", "text/plain; charset=utf-8", "héllo");
            var jobContent = await files.OpenScoped(OperatorFileListExecutor.RunFileType, run.Id.Key, jobId);
            Assert.Equal(Encoding.UTF8.GetBytes("héllo"), jobContent.Match(() => [], value => value.Bytes));
            Assert.Equal("text/plain", jobContent.Match(() => "", value => value.ContentType));

            var graphText = new OperatorFileWriteExecutor(true, true, context, files, settings);
            var jobBinary = new OperatorFileWriteExecutor(false, false, context, files, settings);
            var graphTextId = await Write(graphText, scope, runContext, "text", "text/plain", "abc");
            var jobBinaryId = await Write(jobBinary, scope, runContext, "binary", "application/octet-stream", "BAU=");
            Assert.Equal(Encoding.UTF8.GetBytes("abc"), (await files.OpenScoped(
                OperatorFileListExecutor.GraphFileType, graph.Id.Key, graphTextId)).Match(() => [], value => value.Bytes));
            Assert.Equal(new byte[] { 4, 5 }, (await files.OpenScoped(
                OperatorFileListExecutor.RunFileType, run.Id.Key, jobBinaryId)).Match(() => [], value => value.Bytes));

            await ExerciseDelete(context, files, graph, scope, childScope, runContext, graphId, graphTextId, jobId);

            Guid rolledBack;
            await using (var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable))
            {
                rolledBack = await Write(binary, scope, runContext, "rollback", "application/octet-stream", "AQ==");
                Assert.NotEqual(None, await files.GetScoped(OperatorFileListExecutor.GraphFileType, graph.Id.Key, rolledBack));
                await transaction.RollbackAsync();
            }
            context.ChangeTracker.Clear();
            Assert.Equal(None, await files.GetScoped(OperatorFileListExecutor.GraphFileType, graph.Id.Key, rolledBack));

            var invalid = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                Write(binary, scope, runContext, "x", "text/plain", "%%%"));
            Assert.Equal("operator.files.encoding", invalid.Code);
            invalid = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                Write(binary, scope, runContext, "x", "not a type", "AA=="));
            Assert.Equal("operator.files.content-type", invalid.Code);
            invalid = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                Write(text, scope, runContext, "x", "text/plain", new string('é', 51)));
            Assert.Equal("operator.resource.limit", invalid.Code);
            invalid = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                Write(binary, scope with { GraphId = new VersionedKey<Guid>(Guid.NewGuid(), 1) },
                    runContext, "x", "text/plain", "AA=="));
            Assert.Equal("operator.files.unavailable", invalid.Code);

            if (context.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
            {
                await using var weak = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                await Assert.ThrowsAsync<InvalidOperationException>(() =>
                    Write(binary, scope, runContext, "x", "text/plain", "AA=="));
                await weak.RollbackAsync();
            }

            static async Task ExerciseDelete(
                OperatorTestContext context, IModuleFiles files, OperatorGraph graph,
                OperatorExecutionScopeIdentity scope, OperatorExecutionScopeIdentity childScope,
                OperatorRunContext runContext, Guid graphId, Guid rollbackId, Guid jobId)
            {
                var graphDelete = new OperatorFileDeleteExecutor(true, context, files);
                var jobDelete = new OperatorFileDeleteExecutor(false, context, files);
                var foreignId = await files.Add(new IModuleFiles.Upload(
                    OperatorFileListExecutor.GraphFileType, "foreign", "text/plain", [1]));
                await files.Attach(OperatorFileListExecutor.GraphFileType, Guid.NewGuid(), [foreignId]);
                var unattachedId = await files.Add(new IModuleFiles.Upload(
                    OperatorFileListExecutor.GraphFileType, "unattached", "text/plain", [1]));
                foreach (var id in new[] { jobId, foreignId, unattachedId, Guid.NewGuid() })
                {
                    var error = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                        Delete(graphDelete, scope, runContext, new OperatorText(id.ToString("D"))));
                    Assert.Equal("operator.files.unavailable", error.Code);
                }
                var wrongJobScope = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                    Delete(jobDelete, childScope, runContext, new OperatorText(graphId.ToString("D"))));
                Assert.Equal("operator.files.unavailable", wrongJobScope.Code);
                foreach (var id in new OperatorValue[] { new OperatorText("not-a-guid"), new OperatorText(Guid.Empty.ToString()), new OperatorNumber(1) })
                {
                    var error = await Assert.ThrowsAsync<OperatorExecutionException>(() => Delete(graphDelete, scope, runContext, id));
                    Assert.Equal("operator.files.id", error.Code);
                }
                var missingId = await Assert.ThrowsAsync<OperatorExecutionException>(() => Delete(graphDelete, scope, runContext, null));
                Assert.Equal("operator.files.id", missingId.Code);
                var missingParent = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                    Delete(graphDelete, scope with { GraphId = new VersionedKey<Guid>(Guid.NewGuid(), 1) },
                        runContext, new OperatorText(graphId.ToString("D"))));
                Assert.Equal("operator.files.unavailable", missingParent.Code);

                var authorization = Substitute.For<IOperatorExecutionAuthorization>();
                var granted = new[] { OperatorModule.ReadGrant, OperatorModule.WriteGrant };
                authorization.ValidateAsync(Arg.Any<OperatorCapability>(), Arg.Any<OperatorRunContext>(), Arg.Any<CancellationToken>())
                    .Returns(call => new ValueTask<Validation<ValueTuple>>(
                        call.Arg<OperatorCapability>().RequiredPermissions.All(granted.Contains)
                            ? Valid(default(ValueTuple))
                            : Invalid<ValueTuple>(Error("denied"))));
                var nodeId = Guid.NewGuid();
                var deniedGraph = graph with
                {
                    Nodes = [new OperatorNode(nodeId, "Delete", graphDelete.Capability.Reference,
                        ImmutableDictionary<string, OperatorInput>.Empty
                            .Add("id", new OperatorLiteralInput(new OperatorText(graphId.ToString("D")))), None)]
                };
                var engine = new OperatorExecutionEngine([graphDelete], authorization, NullLogger<OperatorExecutionEngine>.Instance);
                var denied = (await engine.ExecuteAsync(scope.RootRunId, deniedGraph, [], runContext,
                    ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Web))
                    .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), result => result);
                Assert.Equal(OperatorRunStatus.Failed, denied.Run.Status);
                Assert.Equal("operator.authorization.denied", denied.Run.Diagnostic.Match(() => "", value => value.Code));
                await authorization.Received().ValidateAsync(
                    Arg.Is<OperatorCapability>(capability => capability.Reference == graphDelete.Capability.Reference),
                    Arg.Any<OperatorRunContext>(), Arg.Any<CancellationToken>());
                Assert.NotEqual(None, await files.GetScoped(OperatorFileListExecutor.GraphFileType, graph.Id.Key, graphId));

                await using (var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable))
                {
                    Assert.Equal(new OperatorBoolean(true), await Delete(graphDelete, scope, runContext, new OperatorText(rollbackId.ToString("D"))));
                    Assert.Equal(None, await files.GetScoped(OperatorFileListExecutor.GraphFileType, graph.Id.Key, rollbackId));
                    await transaction.RollbackAsync();
                }
                context.ChangeTracker.Clear();
                Assert.NotEqual(None, await files.GetScoped(OperatorFileListExecutor.GraphFileType, graph.Id.Key, rollbackId));
                if (context.Database.ProviderName == "Npgsql.EntityFrameworkCore.PostgreSQL")
                {
                    await using var weak = await context.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
                    await Assert.ThrowsAsync<InvalidOperationException>(() =>
                        Delete(graphDelete, scope, runContext, new OperatorText(rollbackId.ToString("D"))));
                    await weak.RollbackAsync();
                }
                Assert.Equal(new OperatorBoolean(true), await Delete(graphDelete, scope, runContext, new OperatorText(graphId.ToString("D"))));
                Assert.Empty(await context.VfsFiles.OfKey(graphId).ToListAsync());
                var alreadyDeleted = await Assert.ThrowsAsync<OperatorExecutionException>(() =>
                    Delete(graphDelete, scope, runContext, new OperatorText(graphId.ToString("D"))));
                Assert.Equal("operator.files.unavailable", alreadyDeleted.Code);
                Assert.Equal(new OperatorBoolean(true), await Delete(jobDelete, childScope, runContext, new OperatorText(jobId.ToString("D"))));
                Assert.Empty(await context.VfsFiles.OfKey(jobId).ToListAsync());
                Assert.NotEqual(None, await files.GetScoped(OperatorFileListExecutor.GraphFileType, graph.Id.Key, rollbackId));
            }

            static async Task<OperatorValue> Delete(
                IOperatorNodeExecutor executor, OperatorExecutionScopeIdentity scope, OperatorRunContext context, OperatorValue? id)
            {
                var node = Guid.NewGuid();
                var inputs = ImmutableDictionary<string, OperatorValue>.Empty;
                if (id is not null)
                {
                    inputs = inputs.Add("id", id);
                }
                var execution = new OperatorNodeExecution(new OperatorNodeAddress([], node),
                    new OperatorExecutionNode(node, "Delete", executor.Capability.Reference), context, inputs, "test")
                {
                    ScopeIdentity = scope
                };
                var result = (await executor.ExecuteAsync(execution, CancellationToken.None))
                    .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), output => output);
                return result["result"];
            }

            var authorization = Substitute.For<IOperatorExecutionAuthorization>();
            authorization.ValidateAsync(Arg.Any<OperatorCapability>(), Arg.Any<OperatorRunContext>(), Arg.Any<CancellationToken>())
                .Returns(new ValueTask<Validation<ValueTuple>>(Invalid<ValueTuple>(Error("denied"))));
            var nodeId = Guid.NewGuid();
            var deniedGraph = graph with
            {
                Nodes = [new OperatorNode(nodeId, "Write", binary.Capability.Reference,
                    ImmutableDictionary<string, OperatorInput>.Empty
                        .Add("name", new OperatorLiteralInput(new OperatorText("denied")))
                        .Add("contentType", new OperatorLiteralInput(new OperatorText("text/plain")))
                        .Add("value", new OperatorLiteralInput(new OperatorText("AA=="))), None)]
            };
            var countBefore = await context.VfsFiles.CountAsync();
            var engine = new OperatorExecutionEngine([binary], authorization, NullLogger<OperatorExecutionEngine>.Instance);
            var denied = (await engine.ExecuteAsync(run.Id, deniedGraph, [], runContext,
                ImmutableDictionary<string, OperatorValue>.Empty, OperatorHost.Web))
                .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), result => result);
            Assert.Equal(OperatorRunStatus.Failed, denied.Run.Status);
            Assert.Equal(countBefore, await context.VfsFiles.CountAsync());
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    private static async Task<Guid> Write(
        IOperatorNodeExecutor executor, OperatorExecutionScopeIdentity scope, OperatorRunContext context,
        string name, string contentType, string value)
    {
        var node = Guid.NewGuid();
        var execution = new OperatorNodeExecution(new OperatorNodeAddress([], node),
            new OperatorExecutionNode(node, "Write", executor.Capability.Reference), context,
            ImmutableDictionary<string, OperatorValue>.Empty
                .Add("name", new OperatorText(name))
                .Add("contentType", new OperatorText(contentType))
                .Add("value", new OperatorText(value)), "test")
        {
            ScopeIdentity = scope
        };
        var result = (await executor.ExecuteAsync(execution, CancellationToken.None))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), output => output);
        return Guid.Parse(Assert.IsType<OperatorText>(result["result"]).Value);
    }
}

[Trait("Category", "Integration")]
public sealed class OperatorFileWritePostgresIntegrationTests
{
    [Fact]
    public async Task WritesAreScopedBoundedAndTransactionalOnPostgres()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "operator-file-write").Build();
        await postgres.StartAsync();
        await using var context = new OperatorTestContext(
            new DbContextOptionsBuilder<OperatorTestContext>().UseNpgsql(postgres.GetConnectionString()).Options);
        await context.Database.EnsureCreatedAsync();
        await OperatorFileWriteTests.Exercise(context);
    }
}
