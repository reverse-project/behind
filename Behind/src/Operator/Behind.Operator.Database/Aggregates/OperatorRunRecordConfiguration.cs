using Behind.Common.Database;
using Behind.Operator.Database.Converters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Operator.Database.Aggregates;

public sealed class OperatorRunRecordConfiguration : IEntityTypeConfiguration<OperatorRunRecord>
{
    public void Configure(EntityTypeBuilder<OperatorRunRecord> builder)
    {
        builder.ToTable("OperatorRuns");
        builder.HasVersionedKey();
        var state = builder.Property(record => record.State)
            .HasColumnName("StateJson")
            .HasConversion(new OperatorRunValueConverter())
            .IsRequired();
        state.Metadata.SetValueComparer(OperatorRunValueConverter.Comparer);
        builder.Property<Guid>("GraphKey").ValueGeneratedNever();
        builder.Property<long>("GraphVersion").ValueGeneratedNever();
        builder.HasOne<OperatorGraphRecord>().WithMany()
            .HasForeignKey("GraphKey", "GraphVersion")
            .OnDelete(DeleteBehavior.ClientNoAction);
    }
}
