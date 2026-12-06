using Behind.Common.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Operator.Database.Aggregates;

public sealed class OperatorRunRecordConfiguration : IEntityTypeConfiguration<OperatorRunRecord>
{
    public void Configure(EntityTypeBuilder<OperatorRunRecord> builder)
    {
        builder.ToTable("OperatorRuns");
        builder.HasVersionedKey();
        builder.Ignore(record => record.PendingRun);
        builder.Property(record => record.State)
            .HasColumnName("StateJson")
            .IsRequired();
        builder.Property<Guid>("GraphKey").ValueGeneratedNever();
        builder.Property<long>("GraphVersion").ValueGeneratedNever();
        builder.HasOne<OperatorGraphRecord>().WithMany()
            .HasForeignKey("GraphKey", "GraphVersion")
            .OnDelete(DeleteBehavior.ClientNoAction);
    }
}
