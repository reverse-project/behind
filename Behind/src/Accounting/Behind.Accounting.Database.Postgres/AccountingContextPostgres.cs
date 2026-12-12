using Microsoft.EntityFrameworkCore;

namespace Behind.Accounting.Database.Postgres;

public sealed class AccountingContextPostgres(DbContextOptions<AccountingContextPostgres> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(FamilySpaceConfiguration).Assembly);
}
