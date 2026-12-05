using Behind.Common.Database.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Behind.Operator.Database.Sqlite;

public sealed class OperatorContextSqliteFactory : IDesignTimeDbContextFactory<OperatorContextSqlite>
{
    public OperatorContextSqlite CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<OperatorContextSqlite>()
            .UseSqlite("Data Source=operator-design.db",
                sqlite => sqlite.MigrationsHistoryTable(OperatorDatabase.Module.MigrationsHistoryTable))
            .Options);
}
