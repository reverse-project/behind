using Microsoft.EntityFrameworkCore;

namespace Behind.Accounting.Database.Sqlite;

public sealed class AccountingContextSqlite(DbContextOptions<AccountingContextSqlite> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FamilySpaceConfiguration).Assembly);
}
