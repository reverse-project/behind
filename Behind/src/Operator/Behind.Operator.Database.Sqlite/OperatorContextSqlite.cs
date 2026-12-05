using Behind.Operator.Database.Aggregates;
using Microsoft.EntityFrameworkCore;

namespace Behind.Operator.Database.Sqlite;

public sealed class OperatorContextSqlite(DbContextOptions<OperatorContextSqlite> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(OperatorGraphRecordConfiguration).Assembly);
}
