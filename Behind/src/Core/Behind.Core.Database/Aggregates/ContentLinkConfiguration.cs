using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Core.Database.Aggregates;

public sealed class ContentLinkConfiguration : IEntityTypeConfiguration<ContentLink>
{
    public void Configure(EntityTypeBuilder<ContentLink> builder)
    {
        builder.ToTable("ContentLinks");
        builder.HasKey(link => new
        {
            link.OwnerModuleKey,
            link.OwnerResourceKind,
            link.OwnerResourceId,
            link.TargetModuleKey,
            link.TargetResourceKind,
            link.TargetResourceId,
            link.TargetVersion
        });

        builder.Property(link => link.OwnerModuleKey).HasMaxLength(128).IsRequired();
        builder.Property(link => link.OwnerResourceKind).HasMaxLength(128).IsRequired();
        builder.Property(link => link.TargetModuleKey).HasMaxLength(128).IsRequired();
        builder.Property(link => link.TargetResourceKind).HasMaxLength(128).IsRequired();
        builder.HasIndex(link => new
            {
                link.TargetModuleKey,
                link.TargetResourceKind,
                link.TargetResourceId,
                link.TargetVersion
            })
            .HasDatabaseName("IX_ContentLinks_Target");
    }
}
