using Behind.Common.Database;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.FanSub.Database.Aggregates;

public sealed class WikiPageConfiguration : IEntityTypeConfiguration<WikiPage>
{
    public void Configure(EntityTypeBuilder<WikiPage> builder)
    {
        builder.ToTable("FanSubWikiPages");
        builder.HasVersionedKey();
        builder.Property(page => page.Title).HasMaxLength(WikiPage.MaxTitleLength).IsRequired();
        builder.Property(page => page.Body).HasMaxLength(WikiPage.MaxBodyLength).IsRequired();
        builder.Property(page => page.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property<Guid?>("ReferencedIntellectualPropertyId");
        builder.Property<Guid?>("ReferencedWorkId");
        builder.Property<string?>("CoreArticleUrl").HasMaxLength(WikiPage.MaxArticleUrlLength);
        builder.HasIndex("ReferencedIntellectualPropertyId");
        builder.HasIndex("ReferencedWorkId");
    }
}
