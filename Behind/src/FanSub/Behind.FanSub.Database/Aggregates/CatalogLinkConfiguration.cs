using Behind.Common.Database;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.FanSub.Database.Aggregates;

public sealed class CatalogLinkConfiguration : IEntityTypeConfiguration<CatalogLink>
{
    public const string TableName = "FanSubCatalogLinks";

    public void Configure(EntityTypeBuilder<CatalogLink> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.HasAnnotation(SoftDeleteExtensions.SoftDeletableAnnotation, true);
        builder.Property<int>("OwnerScope").IsRequired();
        builder.Property<Guid>("OwnerId").IsRequired();
        builder.Property(entity => entity.Label).HasMaxLength(CatalogLink.MaxLabelLength).IsRequired();
        builder.Property(entity => entity.Url).HasMaxLength(CatalogLink.MaxUrlLength).IsRequired();
        builder.Property(entity => entity.Kind).HasConversion<int>().IsRequired();
        builder.HasIndex("OwnerScope", "OwnerId");
    }
}
