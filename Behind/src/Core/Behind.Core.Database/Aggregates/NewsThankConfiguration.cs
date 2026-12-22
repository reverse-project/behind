using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Core.Database.Aggregates;

public sealed class NewsThankConfiguration : IEntityTypeConfiguration<NewsThank>
{
    public void Configure(EntityTypeBuilder<NewsThank> builder)
    {
        builder.ToTable("NewsThanks");
        builder.HasKey(thank => new
        {
            thank.NewsId,
            thank.ReleaseId,
            thank.ReleaseVersion,
            thank.UserId
        });
        builder.HasIndex(thank => new { thank.ReleaseId, thank.ReleaseVersion, thank.NewsId })
            .HasDatabaseName("IX_NewsThanks_Release");
    }
}
