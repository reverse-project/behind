using System.Data;
using Behind.Common.Database.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Testcontainers.PostgreSql;

namespace Behind.Tests.CommonDatabase;

[Trait("Category", "Integration")]
public sealed class DatabaseTransactionsPostgresIntegrationTests
{
    [Fact]
    public async Task SerializableScopesPreserveOwnershipAndSavepoints()
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image)
            .WithLabel("behind.test", "database-transaction-scopes").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<TransactionDatabase>()
            .UseNpgsql(postgres.GetConnectionString()).Options;
        await using var database = new TransactionDatabase(options);
        await database.Database.EnsureCreatedAsync();
        var module = Module(database);

        await using (var scope = await DatabaseTransactions.BeginSerializable(module))
        {
            Assert.True(scope.OwnsTransaction);
            Assert.False(scope.IsAmbient);
            await Insert(database, "committed");
            await scope.CommitAsync();
        }
        Assert.Null(database.Database.CurrentTransaction);

        await using (var scope = await DatabaseTransactions.BeginSerializable(module))
        {
            await Insert(database, "rolled-back");
            await scope.RollbackAsync();
        }
        Assert.Null(database.Database.CurrentTransaction);

        await using (await DatabaseTransactions.BeginSerializable(module))
        {
            await Insert(database, "disposed");
        }
        Assert.Null(database.Database.CurrentTransaction);

        await using (var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseTransactions.BeginSerializable(module));
            Assert.Same(transaction, database.Database.CurrentTransaction);
            await transaction.RollbackAsync();
        }

        await using (var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            await Insert(database, "before-savepoint");
            await using (var scope = await DatabaseTransactions.BeginSerializable(module))
            {
                Assert.False(scope.OwnsTransaction);
                Assert.True(scope.IsAmbient);
                await scope.CreateSavepointAsync("attempt");
                await Insert(database, "after-savepoint");
                await scope.RollbackToSavepointAsync("attempt");
                await scope.ReleaseSavepointAsync("attempt");
                await scope.CommitAsync();
                await scope.RollbackAsync();
                Assert.Same(transaction, database.Database.CurrentTransaction);
            }
            Assert.Same(transaction, database.Database.CurrentTransaction);
            await Insert(database, "after-scope");
            await transaction.CommitAsync();
        }

        await using var verify = new TransactionDatabase(options);
        var names = await verify.PendingRows.OrderBy(row => row.Name).Select(row => row.Name).ToListAsync();
        Assert.Equal(new[] { "after-scope", "before-savepoint", "committed" }, names);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VersionConflictsRespectTrackerPolicyAndCallerRollback(bool clearTracker)
    {
        using var configuration = new ConfigurationManager();
        configuration.AddJsonFile(Path.Combine(AppContext.BaseDirectory, "postgresql.testsettings.json"));
        var image = configuration["Postgres:Image"]
            ?? throw new InvalidOperationException("Postgres:Image must be configured in postgresql.testsettings.json.");
        await using var postgres = new PostgreSqlBuilder(image)
            .WithLabel("behind.test", "version-conflict-tracker").Build();
        await postgres.StartAsync();
        var options = new DbContextOptionsBuilder<TransactionDatabase>()
            .UseNpgsql(postgres.GetConnectionString()).Options;
        await using var database = new TransactionDatabase(options);
        await database.Database.EnsureCreatedAsync();

        var existing = new VersionedRow("duplicate");
        database.VersionedRows.Add(existing);
        database.Entry(existing).StampVersionedKey(Guid.NewGuid(), 1);
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();

        var module = Module(database);
        await using var transaction = await database.Database.BeginTransactionAsync(IsolationLevel.Serializable);
        await using var scope = await DatabaseTransactions.BeginSerializable(module);
        await scope.CreateSavepointAsync("attempt");
        var pending = new PendingRow(Guid.NewGuid(), "unrelated");
        database.PendingRows.Add(pending);

        var result = await new TestCommands(module, clearTracker).Create("duplicate");

        Assert.IsType<VersionedSaveResult.VersionConflict>(result);
        if (clearTracker)
        {
            Assert.Empty(database.ChangeTracker.Entries());
        }
        else
        {
            Assert.Equal(EntityState.Added, database.Entry(pending).State);
            var failed = Assert.Single(database.ChangeTracker.Entries<VersionedRow>());
            Assert.Equal(EntityState.Added, failed.State);
        }

        await scope.RollbackToSavepointAsync("attempt");
        await scope.ReleaseSavepointAsync("attempt");
        if (!clearTracker)
        {
            Assert.Equal(0, await database.PendingRows.AsNoTracking().CountAsync());
            Assert.Single(database.ChangeTracker.Entries<VersionedRow>()).State = EntityState.Detached;
            await database.SaveChangesAsync();
        }
        await transaction.CommitAsync();

        await using var verify = new TransactionDatabase(options);
        Assert.Equal(1, await verify.VersionedRows.CountAsync());
        Assert.Equal(clearTracker ? 0 : 1, await verify.PendingRows.CountAsync());
    }

    private static IModuleContext Module(DbContext database)
    {
        var module = Substitute.For<IModuleContext>();
        module.Context.Returns(database);
        return module;
    }

    private static Task<int> Insert(TransactionDatabase database, string name) =>
        database.Database.ExecuteSqlAsync(
            $"INSERT INTO \"PendingRows\" (\"Id\", \"Name\") VALUES ({Guid.NewGuid()}, {name})");

    private sealed class TestCommands(IModuleContext context, bool clearTracker)
        : VersionedCommands<VersionedRow, string>(context)
    {
        protected override bool ClearTrackerOnVersionConflict => clearTracker;

        protected override VersionedRow Build(string draft) => new(draft);
    }

    private sealed class VersionedRow(string name)
    {
        public string Name { get; private set; } = name;
    }

    private sealed class PendingRow(Guid id, string name)
    {
        public Guid Id { get; private set; } = id;
        public string Name { get; private set; } = name;
    }

    private sealed class TransactionDatabase(DbContextOptions<TransactionDatabase> options) : DbContext(options)
    {
        public DbSet<VersionedRow> VersionedRows => Set<VersionedRow>();
        public DbSet<PendingRow> PendingRows => Set<PendingRow>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<VersionedRow>().HasVersionedKey();
            modelBuilder.Entity<VersionedRow>().HasIndex(row => row.Name).IsUnique();
            modelBuilder.Entity<PendingRow>().HasKey(row => row.Id);
        }
    }
}
