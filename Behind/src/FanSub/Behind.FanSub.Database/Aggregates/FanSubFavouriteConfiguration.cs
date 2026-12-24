using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.FanSub.Database.Aggregates;

public sealed class FanSubFavouriteConfiguration : IEntityTypeConfiguration<FanSubFavourite>
{
    public void Configure(EntityTypeBuilder<FanSubFavourite> builder)
    {
        builder.ToTable("FanSubFavourites");
        builder.HasKey(favourite => new { favourite.UserId, favourite.TargetKind, favourite.TargetId });
        builder.Property(favourite => favourite.TargetKind).HasMaxLength(16);
        builder.HasIndex(favourite => new { favourite.TargetKind, favourite.TargetId, favourite.UserId });
    }
}
