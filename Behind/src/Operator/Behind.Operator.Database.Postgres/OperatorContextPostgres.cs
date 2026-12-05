using Behind.Operator.Database.Aggregates;
using Microsoft.EntityFrameworkCore;

namespace Behind.Operator.Database.Postgres;

public sealed class OperatorContextPostgres(DbContextOptions<OperatorContextPostgres> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(OperatorGraphRecordConfiguration).Assembly);
}
