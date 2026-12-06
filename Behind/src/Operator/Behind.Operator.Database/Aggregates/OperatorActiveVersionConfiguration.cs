using Behind.Common.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Operator.Database.Aggregates;

public sealed class OperatorActiveVersionConfiguration : IEntityTypeConfiguration<ActiveVersion>
{
    public void Configure(EntityTypeBuilder<ActiveVersion> builder)
    {
        new ActiveVersionConfiguration().Configure(builder);
        builder.ToTable("ActiveVersions", table => table.ExcludeFromMigrations());
    }
}
