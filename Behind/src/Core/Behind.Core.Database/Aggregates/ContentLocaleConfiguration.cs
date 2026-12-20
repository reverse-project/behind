using Behind.Common.Database;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Core.Database.Aggregates;

public sealed class ContentLocaleConfiguration : IEntityTypeConfiguration<ContentLocale>
{
    public const string EntityIdProperty = "EntityId";

    public void Configure(EntityTypeBuilder<ContentLocale> builder)
    {
        builder.ToTable("ContentLocales");
        builder.HasVersionedKey();
        builder.Property(item => item.EntityType).HasMaxLength(200).IsRequired();
        builder.Property<Guid>(EntityIdProperty).IsRequired();
        builder.Property(item => item.Locale).HasMaxLength(100);
        builder.HasIndex(nameof(ContentLocale.EntityType), EntityIdProperty, nameof(ContentLocale.Locale));
        builder.HasIndex(nameof(ContentLocale.EntityType), EntityIdProperty, VersionedColumns.Version).IsUnique();
    }
}
