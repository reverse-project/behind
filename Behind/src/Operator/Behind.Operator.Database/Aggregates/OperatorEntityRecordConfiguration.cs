using Behind.Common.Database;
using Behind.Operator.Database.Converters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Operator.Database.Aggregates;

public sealed class OperatorEntityRecordConfiguration : IEntityTypeConfiguration<OperatorEntityRecord>
{
    public void Configure(EntityTypeBuilder<OperatorEntityRecord> builder)
    {
        builder.ToTable("OperatorEntities");
        builder.HasVersionedKey();
        var document = builder.Property(record => record.Document)
            .HasColumnName("DocumentJson")
            .HasConversion(new OperatorEntityValueConverter())
            .IsRequired();
        document.Metadata.SetValueComparer(OperatorEntityValueConverter.Comparer);
    }
}
