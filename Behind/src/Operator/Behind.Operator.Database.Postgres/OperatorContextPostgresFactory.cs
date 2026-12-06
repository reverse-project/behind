using Behind.Common.Database.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Behind.Operator.Database.Postgres;

public sealed class OperatorContextPostgresFactory : IDesignTimeDbContextFactory<OperatorContextPostgres>
{
    public OperatorContextPostgres CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<OperatorContextPostgres>()
            .UseNpgsql("Host=localhost;Database=behind",
                postgres => postgres.MigrationsHistoryTable(OperatorDatabase.Module.MigrationsHistoryTable))
            .Options);
}
