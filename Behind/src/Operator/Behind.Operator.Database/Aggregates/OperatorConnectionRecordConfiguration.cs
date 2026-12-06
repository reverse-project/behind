using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Operator.Database.Aggregates;

public sealed class OperatorSecretRecordConfiguration : IEntityTypeConfiguration<OperatorSecretRecord>
{
    public void Configure(EntityTypeBuilder<OperatorSecretRecord> builder)
    {
        builder.ToTable("OperatorSecrets");
        builder.HasKey(record => record.Id);
        builder.Property(record => record.Id).ValueGeneratedNever();
        builder.Property(record => record.Name).IsRequired();
        builder.Property(record => record.ProtectedValue).IsRequired();
        builder.Property(record => record.Kind).IsRequired();
        builder.Property(record => record.OwnersJson).IsRequired();
        builder.Property(record => record.Version).IsConcurrencyToken();
    }
}

public sealed class OperatorConnectionRecordConfiguration : IEntityTypeConfiguration<OperatorConnectionRecord>
{
    public void Configure(EntityTypeBuilder<OperatorConnectionRecord> builder)
    {
        builder.ToTable("OperatorConnections");
        builder.HasKey(record => record.Id);
        builder.Property(record => record.Id).ValueGeneratedNever();
        builder.HasOne<OperatorSecretRecord>().WithMany().HasForeignKey(record => record.SecretId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<OperatorSecretRecord>().WithMany().HasForeignKey(record => record.PassphraseSecretId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
