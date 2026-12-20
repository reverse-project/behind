using Behind.Common.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Sport.Database.Aggregates;

public sealed class PlayerSeasonConfiguration : IEntityTypeConfiguration<PlayerSeason>
{
    public const string TableName = "SportPlayerSeasons";

    public void Configure(EntityTypeBuilder<PlayerSeason> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();

        builder.Ignore(playerSeason => playerSeason.Player);
        builder.Ignore(playerSeason => playerSeason.Season);
        builder.Ignore(playerSeason => playerSeason.Team);
        builder.Property<Guid>("PlayerId").IsRequired();
        builder.Property<Guid>("SeasonId").IsRequired();
        builder.Property<Guid>("TeamId").IsRequired();
        builder.Property(playerSeason => playerSeason.ShirtNumber).IsRequired(false);
        builder.Property<Guid?>("PictureId").IsRequired(false);

        builder.HasIndex("PlayerId");
        builder.HasIndex("SeasonId");
        builder.HasIndex("TeamId");
    }
}
