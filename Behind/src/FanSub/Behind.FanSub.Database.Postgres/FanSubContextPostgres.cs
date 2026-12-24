using Behind.Common.Database.Modules;
using Behind.Common.Modules;
using Behind.FanSub.Common;
using Behind.FanSub.Database.Aggregates;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Behind.FanSub.Database.Postgres;

public sealed class FanSubContextPostgres(DbContextOptions<FanSubContextPostgres> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(IntellectualPropertyConfiguration).Assembly);
}

public sealed class FanSubContextPostgresFactory : IDesignTimeDbContextFactory<FanSubContextPostgres>
{
    private const string DesignTimeConnection = "Host=localhost;Database=behind";

    public FanSubContextPostgres CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<FanSubContextPostgres>()
            .UseNpgsql(
                DesignTimeConnection,
                postgres => postgres.MigrationsHistoryTable(
                    new ModuleDescriptor(FanSubModuleNames.Key, FanSubModuleNames.ModuleName).MigrationsHistoryTable))
            .Options);
}
