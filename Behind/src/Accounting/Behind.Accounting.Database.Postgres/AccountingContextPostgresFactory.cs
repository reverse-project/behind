using Behind.Accounting.Common;
using Behind.Common.Database.Modules;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Behind.Accounting.Database.Postgres;

public sealed class AccountingContextPostgresFactory : IDesignTimeDbContextFactory<AccountingContextPostgres>
{
    public AccountingContextPostgres CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AccountingContextPostgres>()
            .UseNpgsql("Host=localhost;Database=behind",
                postgres => postgres.MigrationsHistoryTable(AccountingModule.Descriptor.MigrationsHistoryTable))
            .Options);
}
