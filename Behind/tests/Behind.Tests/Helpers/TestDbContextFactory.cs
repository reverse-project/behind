using Behind.Core.Database;
using Behind.Core.Database.Auditing;
using Behind.Core.Database.Sqlite;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;

namespace Behind.Tests.Helpers;

/// <summary>
/// Creates a shared in-memory SQLite connection whose schema is initialised once.
/// Call <see cref="CreateContext"/> for each test to get an isolated <see cref="CoreContextSqlite"/>.
/// </summary>
public sealed class TestDbContextFactory : IDisposable
{
    private readonly SqliteConnection _connection;

    public TestDbContextFactory()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        using var ctx = CreateContext();
        InitializeSchema(ctx);
    }

    public static void InitializeSchema(DbContext context)
    {
        context.Database.EnsureCreated();
        context.Database.ExecuteSqlRaw("""
            CREATE VIEW "ServiceUsers" AS
            SELECT versioned."Key" AS "Id", versioned."Name", versioned."ApiKeyHash", versioned."Enabled", versioned."Version"
            FROM "ServiceUserVersions" AS versioned
            INNER JOIN (
                SELECT "Key", MAX("Version") AS "Version"
                FROM "ServiceUserVersions"
                GROUP BY "Key"
            ) AS latest ON latest."Key" = versioned."Key" AND latest."Version" = versioned."Version";
            """);

        using var versioning = new VersioningContextSqlite(new DbContextOptionsBuilder<VersioningContextSqlite>()
            .UseSqlite(context.Database.GetDbConnection()).Options);
        versioning.GetService<IRelationalDatabaseCreator>().CreateTables();
    }

    public CoreContextSqlite CreateContext()
    {
        var options = new DbContextOptionsBuilder<CoreContextSqlite>()
            .UseSqlite(_connection)
            .Options;

        return new CoreContextSqlite(options);
    }

    public CoreContextSqlite CreateContext(IInterceptor interceptor)
    {
        var options = new DbContextOptionsBuilder<CoreContextSqlite>()
            .UseSqlite(_connection)
            .AddInterceptors(interceptor)
            .Options;

        return new CoreContextSqlite(options);
    }

    public VersioningContextSqlite CreateVersioningContext() =>
        new(new DbContextOptionsBuilder<VersioningContextSqlite>().UseSqlite(_connection).Options);

    public VersioningContextSqlite CreateAuditedVersioningContext(AuditActor actor, TimeProvider? timeProvider = null)
    {
        var interceptor = new AuditSaveChangesInterceptor(
            () => new FixedAuditActorProvider(actor),
            timeProvider ?? TimeProvider.System
        );

        var options = new DbContextOptionsBuilder<VersioningContextSqlite>()
            .UseSqlite(_connection)
            .AddInterceptors(interceptor)
            .Options;

        return new VersioningContextSqlite(options);
    }

    public CoreContextSqlite CreateAuditedContext(AuditActor actor, TimeProvider? timeProvider = null)
    {
        var interceptor = new AuditSaveChangesInterceptor(
            () => new FixedAuditActorProvider(actor),
            timeProvider ?? TimeProvider.System
        );

        var options = new DbContextOptionsBuilder<CoreContextSqlite>()
            .UseSqlite(_connection)
            .AddInterceptors(interceptor)
            .Options;

        return new CoreContextSqlite(options);
    }

    public void Dispose() => _connection.Dispose();
}
