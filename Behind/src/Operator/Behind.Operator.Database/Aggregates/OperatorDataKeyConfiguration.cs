using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Operator.Database.Aggregates;

public sealed class OperatorDataKeyConfiguration : IEntityTypeConfiguration<OperatorDataKey>
{
    public void Configure(EntityTypeBuilder<OperatorDataKey> builder)
    {
        builder.ToTable("OperatorDataKeys");
        builder.HasKey(record => record.ModelKey);
        builder.Property(record => record.ModelKey).ValueGeneratedNever();
        builder.Property(record => record.ProtectedKey).IsRequired();
    }
}
