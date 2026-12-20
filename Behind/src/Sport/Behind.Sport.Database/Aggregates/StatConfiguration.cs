using Behind.Common.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Sport.Database.Aggregates;

public sealed class StatConfiguration : IEntityTypeConfiguration<Stat>
{
    public const string TableName = "SportStats";

    public void Configure(EntityTypeBuilder<Stat> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();

        builder.Ignore(stat => stat.Season);
        builder.Ignore(stat => stat.StatType);
        builder.Ignore(stat => stat.Player);
        builder.Ignore(stat => stat.Team);
        builder.Property<Guid>("SeasonId").IsRequired();
        builder.Property<Guid>("StatTypeId").IsRequired();
        builder.Property<Guid>("SubjectId").IsRequired();
        builder.Property(stat => stat.Value).IsRequired();

        builder.HasIndex("SeasonId", "StatTypeId");
        builder.HasIndex("SubjectId");
    }
}
