using System.Collections.Immutable;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Common.Storage;
using Behind.Common.WebApi;
using Behind.Core.Database.Commands;
using Behind.Core.Database.Queries;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Domain;
using Behind.Operator.WebApi;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Testcontainers.PostgreSql;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorRunUploadTests
{
    [Fact]
    public async Task ServiceAuthorizationRechecksGrantsAndBindsIdentityAndTrigger()
    {
        var user = Guid.NewGuid();
        var grants = Substitute.For<IModuleServiceUserAuthorization>();
        grants.HoldsGrants(user, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(true);
        var catalog = ModuleCatalog.Create([OperatorModule.Descriptor])
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        using var configuration = new ConfigurationManager();
        var availability = new ModuleAvailability(configuration);
        var authorization = new OperatorServiceExecutionAuthorization(
            user, OperatorTriggerKind.ApplicationEvent, grants, catalog, availability);
        var capability = new OperatorCapability(new OperatorCapabilityReference("operator.test.upload", new Version(1, 0)),
            "operator.test.upload", OperatorNodeKind.Transformer, OperatorStage.Execution, [], [],
            ImmutableHashSet.Create(OperatorHost.Web), [OperatorModule.ReadGrant], false, OperatorRetrySafety.Idempotent);
        var context = new OperatorRunContext(user, OperatorTriggerKind.ApplicationEvent, "upload", DateTimeOffset.UtcNow);
        Assert.True((await authorization.ValidateAsync(capability, context, CancellationToken.None)).IsValid);
        await grants.Received().HoldsGrants(user, Arg.Is<IReadOnlyCollection<string>>(required =>
            required.Contains(OperatorModule.ReadGrant) && required.Contains(OperatorModule.WriteGrant)),
            Arg.Any<CancellationToken>());
        Assert.False((await authorization.ValidateAsync(capability, context with { IdentityId = Guid.NewGuid() },
            CancellationToken.None)).IsValid);
        Assert.False((await authorization.ValidateAsync(capability, context with { Trigger = OperatorTriggerKind.Schedule },
            CancellationToken.None)).IsValid);
        configuration["Backend:Modules:operator"] = "false";
        Assert.False((await authorization.ValidateAsync(capability, context, CancellationToken.None)).IsValid);
        configuration["Backend:Modules:operator"] = "true";
        Assert.True((await authorization.ValidateAsync(capability, context, CancellationToken.None)).IsValid);
        grants.HoldsGrants(user, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(false);
        Assert.False((await authorization.ValidateAsync(capability, context, CancellationToken.None)).IsValid);
        var emptyUser = new OperatorServiceExecutionAuthorization(
            Guid.Empty, OperatorTriggerKind.ApplicationEvent, grants, catalog, availability);
        Assert.False((await emptyUser.ValidateAsync(capability, context with { IdentityId = Guid.Empty },
            CancellationToken.None)).IsValid);
    }

    [Fact]
    public async Task InitialUploadAndRunCommitTogetherOnSqlite()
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
        var root = Path.Combine(Path.GetTempPath(), $"behind-operator-upload-{Guid.NewGuid():N}");
        try
        {
            var store = new DirectoryContentStore(root);
            IModuleFiles files = new ModuleFiles(context, new VfsCommands(context, store), new VfsQueries(context, store));
            var executor = new InspectFileExecutor(context, files);
            var nodeId = Guid.NewGuid();
            var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Upload",
                [new OperatorNode(nodeId, "Inspect", executor.Capability.Reference,
                    ImmutableDictionary<string, OperatorInput>.Empty.Add("ids", new OperatorGraphInput("files")), None)],
                [], [], [], OperatorErrorPolicy.Stop, None)
            {
                Inputs = [new OperatorPort("files", OperatorDataType.TextList, true)]
            };
            Assert.IsType<VersionedSaveResult.Saved>(await OperatorGraphMapTestHelper.Save(context, graph, [], 0));
            var document = new OperatorGraphDocument(graph, []);
            var runContext = new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.ApplicationEvent,
                "upload-test", DateTimeOffset.UtcNow);
            var started = OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph, runContext)
                .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
            var commands = new OperatorRunCommands(context, context.RunStorage, files);
            var authorization = Substitute.For<IOperatorExecutionAuthorization>();
            authorization.ValidateAsync(Arg.Any<OperatorCapability>(), Arg.Any<OperatorRunContext>(), Arg.Any<CancellationToken>())
                .Returns(new ValueTask<Validation<ValueTuple>>(Valid(default(ValueTuple))));
            var upload = new OperatorRunUpload(files,
                [new OperatorRunUploadFile("one.bin", "application/octet-stream", [1, 2, 3]),
                    new OperatorRunUploadFile("two.bin", "application/octet-stream", [4, 5])], "files");

            var result = await Execute(started, upload);
            Assert.True(result.Error.IsNone());
            Assert.Equal(1, executor.ExecutionCount);
            var run = result.Result.Match(() => throw new InvalidOperationException(), value => value.Run);
            Assert.Equal(OperatorRunStatus.Succeeded, run.Status);
            var ids = Assert.IsType<OperatorTextList>(run.Inputs.Match(
                () => throw new InvalidOperationException(), values => values["files"])).Values;
            Assert.Equal(2, ids.Length);
            foreach (var id in ids.Select(Guid.Parse))
            {
                Assert.NotEqual(None, await files.GetScoped(OperatorFileTypes.RunFiles, started.Id.Key, id));
                Assert.Equal(None, await files.GetScoped(OperatorFileTypes.RunFiles, Guid.NewGuid(), id));
            }
            context.ChangeTracker.Clear();
            var initial = await context.OperatorRuns.OfVersion(started.Id).SingleAsync();
            Assert.Equal(ids.ToArray(), Assert.IsType<OperatorTextList>(context.ReadRun(initial).Inputs.Match(
                () => throw new InvalidOperationException(), values => values["files"])).Values.ToArray());

            var before = await context.VfsFiles.CountAsync();
            var duplicate = await Execute(started, upload);
            Assert.Equal("operator.execution.initialPersistence.failed", duplicate.Error.Match(() => "", value => value));
            Assert.Equal(1, executor.ExecutionCount);
            Assert.Equal(before, await context.VfsFiles.CountAsync());

            var broken = Substitute.For<IModuleFiles>();
            broken.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>())
                .Returns(call => files.Add(call.Arg<IModuleFiles.Upload>(), call.Arg<CancellationToken>()));
            broken.Attach(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
                .Returns(call => files.Attach(call.Arg<string>(), call.Arg<Guid>(),
                    call.Arg<IReadOnlyCollection<Guid>>(), call.Arg<CancellationToken>()));
            var checkedFiles = 0;
            broken.GetScoped(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    if (++checkedFiles == 2)
                    {
                        return Task.FromResult<Option<IModuleFiles.FileMetadata>>(None);
                    }
                    var keys = call.Args().OfType<Guid>().ToArray();
                    return files.GetScoped(call.Arg<string>(), keys[0], keys[1], call.Arg<CancellationToken>());
                });
            var next = started with { Id = new VersionedKey<Guid>(Guid.NewGuid(), 1) };
            var failed = await Execute(next, upload with { Files = broken });
            Assert.Equal("operator.execution.initialPersistence.failed", failed.Error.Match(() => "", value => value));
            Assert.False(await context.OperatorRuns.OfKey(next.Id.Key).AnyAsync());
            Assert.Equal(before, await context.VfsFiles.CountAsync());

            using (var cancellation = new CancellationTokenSource())
            {
                broken.GetScoped(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                    .Returns(_ =>
                    {
                        cancellation.Cancel();
                        return Task.FromCanceled<Option<IModuleFiles.FileMetadata>>(cancellation.Token);
                    });
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    OperatorRunExecutor.ExecuteWithUpload(next, document,
                        ImmutableDictionary<string, OperatorValue>.Empty, [executor], authorization, commands, context,
                        NullLogger<OperatorExecutionEngine>.Instance, upload with { Files = broken }, cancellation.Token));
            }
            Assert.False(await context.OperatorRuns.OfKey(next.Id.Key).AnyAsync());
            Assert.Equal(before, await context.VfsFiles.CountAsync());

            var invalid = await Execute(next, upload with { InputName = "missing" });
            Assert.Equal("operator.execution.inputs.invalid", invalid.Error.Match(() => "", value => value));
            Assert.Equal(before, await context.VfsFiles.CountAsync());
            Assert.Equal(1, executor.ExecutionCount);

            await using (var transaction = await context.Database.BeginTransactionAsync())
            {
                var uncommitted = await Execute(next, upload);
                Assert.Equal("operator.execution.initialPersistence.failed", uncommitted.Error.Match(() => "", value => value));
                await transaction.RollbackAsync();
            }
            Assert.True(await new OperatorGraphCommands(context, files).Delete(graph.Id.Key));
            var deleted = await Execute(next, upload);
            Assert.Equal("operator.execution.initialPersistence.failed", deleted.Error.Match(() => "", value => value));
            Assert.False(await context.OperatorRuns.OfKey(next.Id.Key).AnyAsync());
            Assert.Equal(before, await context.VfsFiles.CountAsync());
            Assert.Equal(1, executor.ExecutionCount);

            async Task<OperatorRunExecution> Execute(OperatorRun candidate, OperatorRunUpload candidateUpload) =>
                await OperatorRunExecutor.ExecuteWithUpload(candidate, document,
                    ImmutableDictionary<string, OperatorValue>.Empty, [executor], authorization, commands, context,
                    NullLogger<OperatorExecutionEngine>.Instance, candidateUpload, CancellationToken.None);
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    private sealed class InspectFileExecutor(OperatorTestContext context, IModuleFiles files) : IOperatorNodeExecutor
    {
        public int ExecutionCount { get; private set; }

        public OperatorCapability Capability { get; } = new(
            new OperatorCapabilityReference("operator.test.upload-inspect", new Version(1, 0, 0)),
            "operator.test.upload-inspect", OperatorNodeKind.EntityOperation, OperatorStage.Execution,
            [new OperatorPort("ids", OperatorDataType.TextList, true)], [],
            ImmutableHashSet.Create(OperatorHost.Web), [], false, OperatorRetrySafety.Idempotent);

        public async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
            OperatorNodeExecution execution, CancellationToken cancellationToken)
        {
            ExecutionCount++;
            Assert.Null(context.Database.CurrentTransaction);
            var scope = execution.ScopeIdentity.Match(() => throw new InvalidOperationException(), value => value);
            Assert.True(await context.OperatorRuns.OfVersion(scope.RootRunId).AnyAsync(cancellationToken));
            var ids = Assert.IsType<OperatorTextList>(execution.Inputs["ids"]).Values;
            Assert.Equal(2, ids.Length);
            var first = await files.OpenScoped(OperatorFileTypes.RunFiles, scope.RootRunId.Key, Guid.Parse(ids[0]), cancellationToken);
            var second = await files.OpenScoped(OperatorFileTypes.RunFiles, scope.RootRunId.Key, Guid.Parse(ids[1]), cancellationToken);
            Assert.Equal(new byte[] { 1, 2, 3 }, first.Match(() => [], value => value.Bytes));
            Assert.Equal(new byte[] { 4, 5 }, second.Match(() => [], value => value.Bytes));
            return Valid(ImmutableDictionary<string, OperatorValue>.Empty);
        }
    }
}

[Trait("Category", "Integration")]
public sealed class OperatorRunUploadPostgresIntegrationTests
{
    [Fact]
    public async Task InitialUploadAndRunCommitTogetherOnPostgres()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured.");
        await using var postgres = new PostgreSqlBuilder(image).WithLabel("behind.test", "operator-upload-run").Build();
        await postgres.StartAsync();
        await using var context = new OperatorTestContext(
            new DbContextOptionsBuilder<OperatorTestContext>().UseNpgsql(postgres.GetConnectionString()).Options);
        await context.Database.EnsureCreatedAsync();
        await OperatorRunUploadTests.Exercise(context);
        await ConcurrentVisibility(postgres.GetConnectionString());
    }

    private static async Task ConcurrentVisibility(string connectionString)
    {
        var pause = new PauseInitialRunInterceptor();
        await using var writer = new OperatorTestContext(
            new DbContextOptionsBuilder<OperatorTestContext>().UseNpgsql(connectionString).AddInterceptors(pause).Options);
        await using var observer = new OperatorTestContext(
            new DbContextOptionsBuilder<OperatorTestContext>().UseNpgsql(connectionString).Options);
        var graph = new OperatorGraph(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Visibility",
            [], [], [], [], OperatorErrorPolicy.Stop, None)
        {
            Inputs = [new OperatorPort("files", OperatorDataType.TextList, true)]
        };
        var record = new OperatorGraphRecord(OperatorGraphMapTestHelper.Map(graph));
        writer.OperatorGraphs.Add(record);
        writer.Entry(record).StampVersionedKey(graph.Id.Key, graph.Id.Version);
        await writer.SaveChangesAsync();
        var run = OperatorRun.Start(new VersionedKey<Guid>(Guid.NewGuid(), 1), graph,
                new OperatorRunContext(Guid.NewGuid(), OperatorTriggerKind.ApplicationEvent, "visibility", DateTimeOffset.UtcNow))
            .Match(errors => throw new InvalidOperationException(string.Join("; ", errors)), value => value);
        var root = Path.Combine(Path.GetTempPath(), $"behind-operator-upload-visibility-{Guid.NewGuid():N}");
        try
        {
            var store = new DirectoryContentStore(root);
            IModuleFiles real = new ModuleFiles(writer, new VfsCommands(writer, store), new VfsQueries(writer, store));
            var paused = Substitute.For<IModuleFiles>();
            var fileAdded = new TaskCompletionSource<Guid>(TaskCreationOptions.RunContinuationsAsynchronously);
            paused.Add(Arg.Any<IModuleFiles.Upload>(), Arg.Any<CancellationToken>())
                .Returns(async call =>
                {
                    var id = await real.Add(call.Arg<IModuleFiles.Upload>(), call.Arg<CancellationToken>());
                    fileAdded.TrySetResult(id);
                    return id;
                });
            paused.Attach(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<IReadOnlyCollection<Guid>>(), Arg.Any<CancellationToken>())
                .Returns(call => real.Attach(call.Arg<string>(), call.Arg<Guid>(),
                    call.Arg<IReadOnlyCollection<Guid>>(), call.Arg<CancellationToken>()));
            paused.GetScoped(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(call =>
                {
                    var ids = call.Args().OfType<Guid>().ToArray();
                    return real.GetScoped(call.Arg<string>(), ids[0], ids[1], call.Arg<CancellationToken>());
                });
            var upload = new OperatorRunUpload(paused,
                [new OperatorRunUploadFile("file.bin", "application/octet-stream", [1])], "files");
            var execution = OperatorRunExecutor.ExecuteWithUpload(run, new OperatorGraphDocument(graph, []),
                ImmutableDictionary<string, OperatorValue>.Empty, [], Substitute.For<IOperatorExecutionAuthorization>(),
                new OperatorRunCommands(writer, writer.RunStorage, real), writer,
                NullLogger<OperatorExecutionEngine>.Instance, upload, CancellationToken.None);
            try
            {
                await pause.Ready.Task.WaitAsync(TimeSpan.FromSeconds(30));
                var fileId = await fileAdded.Task.WaitAsync(TimeSpan.FromSeconds(30));
                Assert.False(await observer.VfsFiles.OfKey(fileId).AnyAsync());
                Assert.False(await observer.OperatorRuns.OfKey(run.Id.Key).AnyAsync());
            }
            finally
            {
                pause.Resume.TrySetResult();
            }
            var result = await execution.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(result.Error.IsNone());
            Assert.Equal(2, await observer.OperatorRuns.OfKey(run.Id.Key).CountAsync());
            Assert.Equal(2, await observer.VfsFiles.CountAsync(file =>
                file.ParentId == run.Id.Key || file.ParentId == null && file.FileName == "file.bin"));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                Directory.Delete(root, true);
            }
        }
    }

    private sealed class PauseInitialRunInterceptor : SaveChangesInterceptor
    {
        private bool _initialRun;
        public TaskCompletionSource Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            _initialRun = eventData.Context!.ChangeTracker.Entries<OperatorRunRecord>()
                .Any(entry => entry.State == EntityState.Added && (long)entry.Property("Version").CurrentValue! == 1);
            return ValueTask.FromResult(result);
        }

        public override async ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (_initialRun)
            {
                _initialRun = false;
                Ready.TrySetResult();
                await Resume.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }
            return result;
        }
    }
}
