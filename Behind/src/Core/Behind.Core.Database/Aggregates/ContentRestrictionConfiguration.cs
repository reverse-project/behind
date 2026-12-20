using Behind.Common.Database;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Core.Database.Aggregates;

public sealed class ContentRestrictionConfiguration : IEntityTypeConfiguration<ContentRestriction>
{
    public const string EntityIdProperty = "EntityId";

    public void Configure(EntityTypeBuilder<ContentRestriction> builder)
    {
        builder.ToTable("ContentRestrictions");
        builder.HasVersionedKey();
        builder.Property(item => item.EntityType).HasMaxLength(200).IsRequired();
        builder.Property<Guid>(EntityIdProperty).IsRequired();
        builder.Property(item => item.MinimumAge).IsRequired();
        builder.HasIndex(nameof(ContentRestriction.EntityType), EntityIdProperty);
    }
}
