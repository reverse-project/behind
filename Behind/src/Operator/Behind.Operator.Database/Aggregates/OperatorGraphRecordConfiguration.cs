using Behind.Common.Database;
using Behind.Operator.Database.Converters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Operator.Database.Aggregates;

public sealed class OperatorGraphRecordConfiguration : IEntityTypeConfiguration<OperatorGraphRecord>
{
    public void Configure(EntityTypeBuilder<OperatorGraphRecord> builder)
    {
        builder.ToTable("OperatorGraphs");
        builder.HasVersionedKey();
        var document = builder.Property(record => record.Document)
            .HasColumnName("DocumentJson")
            .HasConversion(new OperatorGraphValueConverter())
            .IsRequired();
        document.Metadata.SetValueComparer(OperatorGraphValueConverter.Comparer);
    }
}
