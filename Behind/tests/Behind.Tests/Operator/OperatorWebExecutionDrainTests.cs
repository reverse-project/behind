using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Encodings.Web;
using Behind.Common;
using Behind.Common.Database;
using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.Common.WebApi;
using Behind.Core.Database.Sqlite;
using Behind.Operator.Common;
using Behind.Operator.Database;
using Behind.Operator.Database.Commands;
using Behind.Operator.Database.Sqlite;
using Behind.Operator.Domain;
using Behind.Operator.WebApi;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using static Behind.Common.FunctionalExtensions;

namespace Behind.Tests.Operator;

public sealed class OperatorWebExecutionDrainTests
{
    [Fact]
    public async Task ShutdownRejectsNewRunsAndWaitsForAdmittedRunToPersist()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        await using var core = new CoreContextSqlite(new DbContextOptionsBuilder<CoreContextSqlite>()
            .UseSqlite(connection).Options);
        await core.Database.MigrateAsync();
        await using var versioning = new VersioningContextSqlite(new DbContextOptionsBuilder<VersioningContextSqlite>()
            .UseSqlite(connection, provider => provider.MigrationsHistoryTable(VersioningContextSqlite.MigrationsHistoryTable)).Options);
        await versioning.Database.MigrateAsync();
        await using var migration = new OperatorContextSqlite(new DbContextOptionsBuilder<OperatorContextSqlite>()
            .UseSqlite(connection, provider => provider.MigrationsHistoryTable(OperatorDatabase.Module.MigrationsHistoryTable)).Options);
        await migration.Database.MigrateAsync();
        await using var database = new OperatorTestContext(
            new DbContextOptionsBuilder<OperatorTestContext>().UseSqlite(connection).Options);
        var storage = new MemoryRunStorage();
        var executor = new BlockingExecutor();
        var entity = new OperatorEntityDocument(new VersionedKey<Guid>(Guid.NewGuid(), 1), "Blocking",
            new OperatorNodeDefinition(executor.Capability.Reference));
        Assert.IsType<VersionedSaveResult.Saved>(await new OperatorEntityCommands(database, storage).Save(entity, 0));
        var graphId = new VersionedKey<Guid>(Guid.NewGuid(), 1);
        var graph = new OperatorGraphMap(graphId, "Shutdown",
            [new OperatorMappedNode(Guid.NewGuid(), entity.Id.Key, ImmutableDictionary<string, OperatorInput>.Empty, None)],
            [], [], [], [], [], [], OperatorErrorPolicy.Stop, None);
        Assert.IsType<VersionedSaveResult.Saved>(await new OperatorGraphCommands(database, database.ModuleFiles)
            .Save(new OperatorGraphMapDocument(graph), 0));

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.AddDataProtection().UseEphemeralDataProtectionProvider();
        builder.Services.AddAuthentication("test").AddScheme<AuthenticationSchemeOptions, TestAuthentication>("test", _ => { });
        builder.Services.AddAuthorization(options =>
            options.AddPolicy(OperatorModule.WriteGrant, policy => policy.RequireClaim("grant", OperatorModule.WriteGrant)));
        builder.Services.AddSingleton<IOperatorContext>(database);
        builder.Services.AddSingleton<IOperatorRunStorage>(storage);
        builder.Services.AddSingleton(Substitute.For<IOperatorDataStorage>());
        builder.Services.AddSingleton(database.ModuleFiles);
        builder.Services.AddScoped<OperatorGraphCommands>();
        builder.Services.AddScoped<OperatorEntityCommands>();
        builder.Services.AddScoped<OperatorGraphMaterializer>();
        builder.Services.AddScoped<OperatorRunCommands>();
        builder.Services.AddScoped<OperatorDataCommands>();
        builder.Services.AddScoped<IOperatorDataManagement, OperatorDataManagement>();
        builder.Services.AddScoped<IOperatorReportManagement, OperatorReportManagement>();
        builder.Services.AddSingleton(Substitute.For<IModuleCreationOrder>());
        builder.Services.AddSingleton(Substitute.For<IModuleServiceUserAuthorization>());
        builder.Services.AddOptions<OperatorUploadConfiguration>();
        builder.Services.AddOptions<OperatorBuiltInNodeConfiguration>();
        builder.Services.AddSingleton<IModuleIdentity, TestIdentity>();
        builder.Services.AddSingleton<IOperatorNodeExecutor>(executor);
        builder.Services.AddModule(OperatorModule.Descriptor);
        builder.Services.AddSingleton<ModuleAvailability>();
        builder.Services.AddSingleton<OperatorInProcessExecutionDrain>();
        builder.Services.AddHostedService<OperatorExecutionDrainService>();
        await using var application = builder.Build();
        application.UseAuthentication();
        application.UseAuthorization();
        application.UseOperator();
        await application.StartAsync();
        var address = application.Services.GetRequiredService<Microsoft.AspNetCore.Hosting.Server.IServer>()
            .Features.Get<Microsoft.AspNetCore.Hosting.Server.Features.IServerAddressesFeature>()!.Addresses.Single();
        using var client = new HttpClient { BaseAddress = new Uri(address) };
        var path = $"/operator/graphs/{graphId.Key}/versions/1/runs";
        var running = client.PostAsJsonAsync(path, new { inputs = new { } });
        var runId = await executor.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        application.Services.GetRequiredService<IHostApplicationLifetime>().StopApplication();
        using var rejected = await client.PostAsJsonAsync(path, new { inputs = new { } });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, rejected.StatusCode);
        Assert.Equal(1, executor.ExecutionCount);

        var stopping = application.StopAsync();
        Assert.False(stopping.IsCompleted);
        executor.Release.SetResult();
        using var response = await running.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await stopping.WaitAsync(TimeSpan.FromSeconds(10));
        database.ChangeTracker.Clear();
        var records = await database.OperatorRuns.OfKey(runId).ToListAsync();
        Assert.Equal(2, records.Count);
        Assert.Equal(OperatorRunStatus.Succeeded, storage.Runs[new VersionedKey<Guid>(runId, 2)].Status);
    }

    private sealed class BlockingExecutor : IOperatorNodeExecutor
    {
        public TaskCompletionSource<Guid> Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int ExecutionCount { get; private set; }
        public OperatorCapability Capability { get; } = new(
            new OperatorCapabilityReference("operator.test.drain", new Version(1, 0, 0)),
            "operator.test.drain", OperatorNodeKind.Transformer, OperatorStage.Execution, [], [],
            ImmutableHashSet.Create(OperatorHost.Web), [], false, OperatorRetrySafety.Idempotent);

        public async ValueTask<Validation<ImmutableDictionary<string, OperatorValue>>> ExecuteAsync(
            OperatorNodeExecution execution, CancellationToken cancellationToken)
        {
            ExecutionCount++;
            Started.SetResult(Guid.Parse(execution.IdempotencyKey.Split(':')[0]));
            await Release.Task.WaitAsync(cancellationToken);
            return Valid(ImmutableDictionary<string, OperatorValue>.Empty);
        }
    }

    private sealed class MemoryRunStorage : IOperatorRunStorage
    {
        public ConcurrentDictionary<VersionedKey<Guid>, OperatorRun> Runs { get; } = new();

        public string Protect(OperatorRun run)
        {
            Runs[run.Id] = run;
            return run.Id.Key.ToString("D") + ":" + run.Id.Version;
        }

        public OperatorRun Read(string snapshot, VersionedKey<Guid> runId, VersionedKey<Guid> graphId) => Runs[runId];
    }

    private sealed class TestIdentity : IModuleIdentity
    {
        public Task<Guid?> UserId(HttpContext context) => Task.FromResult<Guid?>(Guid.Parse(
            context.User.FindFirstValue(ClaimTypes.NameIdentifier)!));
    }

    private sealed class TestAuthentication(
        IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            var principal = new ClaimsPrincipal(new ClaimsIdentity(
                [new Claim(ClaimTypes.NameIdentifier, Guid.NewGuid().ToString()),
                    new Claim("grant", OperatorModule.WriteGrant)], Scheme.Name));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, Scheme.Name)));
        }
    }
}
