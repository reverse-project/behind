using Behind.Common.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Operator.Database.Aggregates;

public sealed class OperatorDataRecordConfiguration : IEntityTypeConfiguration<OperatorDataRecord>
{
    public void Configure(EntityTypeBuilder<OperatorDataRecord> builder)
    {
        builder.ToTable("OperatorDataRecords");
        builder.HasVersionedKey();
        builder.Property(record => record.ModelKey).IsRequired();
        builder.Property(record => record.ModelVersion).IsRequired();
        builder.Property(record => record.IdentityFingerprint).IsRequired();
        builder.Property(record => record.DataFingerprint).IsRequired();
        builder.Property(record => record.ProtectedValues).IsRequired();
        builder.HasIndex(nameof(OperatorDataRecord.ModelKey), nameof(OperatorDataRecord.IdentityFingerprint), "Version")
            .IsUnique().HasDatabaseName("UX_OperatorDataIdentityRevision");
        builder.HasOne<OperatorEntityRecord>().WithMany()
            .HasForeignKey(nameof(OperatorDataRecord.ModelKey), nameof(OperatorDataRecord.ModelVersion))
            .OnDelete(DeleteBehavior.ClientNoAction);
        builder.HasOne<OperatorDataKey>().WithMany()
            .HasForeignKey(nameof(OperatorDataRecord.ModelKey))
            .OnDelete(DeleteBehavior.ClientNoAction);
    }
}
