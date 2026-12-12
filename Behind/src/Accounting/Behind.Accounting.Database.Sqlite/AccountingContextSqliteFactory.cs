using Behind.Accounting.Common;
using Behind.Common.Database.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Behind.Accounting.Database.Sqlite;

public sealed class AccountingContextSqliteFactory : IDesignTimeDbContextFactory<AccountingContextSqlite>
{
    public AccountingContextSqlite CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AccountingContextSqlite>()
            .UseSqlite("Data Source=accounting-design.db",
                sqlite => sqlite.MigrationsHistoryTable(AccountingModule.Descriptor.MigrationsHistoryTable))
            .Options);
}
