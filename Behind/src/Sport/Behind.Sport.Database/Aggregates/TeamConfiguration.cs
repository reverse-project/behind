using Behind.Common.Database;
using Behind.Sport.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Sport.Database.Aggregates;

public sealed class TeamConfiguration : IEntityTypeConfiguration<Team>
{
    public const string TableName = "SportTeams";

    public void Configure(EntityTypeBuilder<Team> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();

        builder.Ignore(team => team.Discipline);
        builder.Property<Guid>("DisciplineId").IsRequired();
        builder.Property(team => team.Name).HasMaxLength(Team.MaxNameLength).IsRequired();
        builder.Property(team => team.ShortName).HasMaxLength(Team.MaxShortNameLength).IsRequired(false);
        builder.Property(team => team.City).HasMaxLength(Team.MaxCityLength).IsRequired(false);
        builder.Property(team => team.Country).HasMaxLength(Team.MaxCountryLength).IsRequired(false);
        builder.Property(team => team.FoundedYear).IsRequired(false);
        builder.Property(team => team.Description).HasMaxLength(Team.MaxDescriptionLength).IsRequired(false);
        builder.Property<Guid?>("LogoId").IsRequired(false);

        builder.HasIndex("DisciplineId");
    }
}
