using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Aggregates;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Behind.FanSub.Database.Sqlite;

public sealed class FanSubContextSqlite(DbContextOptions<FanSubContextSqlite> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IntellectualPropertyConfiguration).Assembly);
}

public sealed class FanSubContextSqliteFactory : IDesignTimeDbContextFactory<FanSubContextSqlite>
{
    private const string DesignTimeConnection = "Data Source=fansub-design.db";

    public FanSubContextSqlite CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<FanSubContextSqlite>()
            .UseSqlite(
                DesignTimeConnection,
                sqlite => sqlite.MigrationsHistoryTable(
                    new ModuleDescriptor(FanSubModuleNames.Key, FanSubModuleNames.ModuleName).MigrationsHistoryTable))
            .Options);
}
