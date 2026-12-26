using System.Collections.Immutable;
using System.Text.Json;
using Behind.Common.Database;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.FanSub.Database.Aggregates;

public sealed class FanSubTeamConfiguration : IEntityTypeConfiguration<FanSubTeam>
{
    public const string TableName = "FanSubTeams";

    public void Configure(EntityTypeBuilder<FanSubTeam> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property(entity => entity.FullName).HasMaxLength(FanSubTeam.MaxFullNameLength).IsRequired();
        builder.Property(entity => entity.ShortCode).HasMaxLength(FanSubTeam.MaxShortCodeLength).IsRequired();
        builder.Property(entity => entity.Members)
            .HasConversion(
                members => JsonSerializer.Serialize(members),
                json => JsonSerializer.Deserialize<ImmutableArray<string>>(json))
            .IsRequired();
        builder.Property(entity => entity.MemberStatuses)
            .HasConversion(
                statuses => JsonSerializer.Serialize(statuses),
                json => JsonSerializer.Deserialize<ImmutableArray<FanSubTeamMemberStatus>>(json))
            .IsRequired(false);
        builder.Property<string?>("WebsiteUrl").HasMaxLength(FanSubTeam.MaxWebsiteUrlLength);
        builder.Property(entity => entity.Description).HasMaxLength(FanSubTeam.MaxDescriptionLength).IsRequired();
        builder.Property<Guid?>("LogoId").IsRequired(false);
        builder.HasIndex(entity => entity.ShortCode);
    }
}

public sealed class IntellectualPropertyConfiguration : IEntityTypeConfiguration<IntellectualProperty>
{
    public const string TableName = "FanSubIntellectualProperties";
    public const string HeaderImageIdProperty = "HeaderImageId";
    public const string CoverImageIdProperty = "CoverImageId";

    public void Configure(EntityTypeBuilder<IntellectualProperty> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property(entity => entity.Name).HasMaxLength(IntellectualProperty.MaxNameLength).IsRequired();
        builder.Property(entity => entity.Description).HasMaxLength(IntellectualProperty.MaxDescriptionLength).IsRequired();
        builder.Property<Guid?>(HeaderImageIdProperty).IsRequired(false);
        builder.Property<Guid?>(CoverImageIdProperty).IsRequired(false);
        builder.HasIndex(entity => entity.Name);
    }
}

public sealed class WorkConfiguration : IEntityTypeConfiguration<Work>
{
    public const string TableName = "FanSubWorks";

    public void Configure(EntityTypeBuilder<Work> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("IntellectualPropertyId").IsRequired();
        builder.Property(entity => entity.Name).HasMaxLength(Work.MaxNameLength).IsRequired();
        builder.Property(entity => entity.Description).HasMaxLength(Work.MaxDescriptionLength).IsRequired();
        builder.Property(entity => entity.Kind).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(entity => entity.Status).HasConversion<string>().HasMaxLength(32)
            .HasDefaultValue(WorkStatus.Active).IsRequired();
        builder.Property(entity => entity.TranslationProgress)
            .HasConversion(
                progress => JsonSerializer.Serialize(progress),
                json => JsonSerializer.Deserialize<ImmutableArray<WorkTranslationProgress>>(json))
            .HasDefaultValueSql("'[]'").IsRequired();
        builder.Property<Guid?>(IntellectualPropertyConfiguration.CoverImageIdProperty).IsRequired(false);
        builder.HasIndex("IntellectualPropertyId");
        builder.HasIndex(entity => entity.Name);
    }
}

public sealed class WorkUnitConfiguration : IEntityTypeConfiguration<WorkUnit>
{
    public const string TableName = "FanSubWorkUnits";

    public void Configure(EntityTypeBuilder<WorkUnit> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("WorkId").IsRequired();
        builder.Property<Guid?>("WorkGroupId");
        builder.Property(entity => entity.Name).HasMaxLength(WorkUnit.MaxNameLength).IsRequired();
        builder.Property(entity => entity.Position).IsRequired();
        builder.Property(entity => entity.IsFiller).HasDefaultValue(false).IsRequired();
        builder.Property<Guid?>(IntellectualPropertyConfiguration.CoverImageIdProperty).IsRequired(false);
        builder.HasIndex("WorkId", nameof(WorkUnit.Position));
    }
}

public sealed class WorkGroupConfiguration : IEntityTypeConfiguration<WorkGroup>
{
    public const string TableName = "FanSubWorkGroups";

    public void Configure(EntityTypeBuilder<WorkGroup> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("WorkId").IsRequired();
        builder.Property(entity => entity.Name).HasMaxLength(WorkGroup.MaxNameLength).IsRequired();
        builder.Property(entity => entity.Position).IsRequired();
        builder.Property<int?>("TotalUnits");
        builder.Property<Guid?>(IntellectualPropertyConfiguration.CoverImageIdProperty);
        builder.HasIndex("WorkId", nameof(WorkGroup.Position));
    }
}

public sealed class WorkRelationshipConfiguration : IEntityTypeConfiguration<WorkRelationship>
{
    public const string TableName = "FanSubWorkRelationships";

    public void Configure(EntityTypeBuilder<WorkRelationship> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("SourceWorkId").IsRequired();
        builder.Property<Guid>("TargetWorkId").IsRequired();
        builder.Property(entity => entity.Kind).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.HasIndex("SourceWorkId");
        builder.HasIndex("TargetWorkId");
    }
}

public sealed class GenreConfiguration : IEntityTypeConfiguration<Genre>
{
    public const string TableName = "FanSubGenres";

    public void Configure(EntityTypeBuilder<Genre> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property(entity => entity.Name).HasMaxLength(Genre.MaxNameLength).IsRequired();
        builder.HasIndex(entity => entity.Name);
    }
}

public sealed class CatalogAliasConfiguration : IEntityTypeConfiguration<CatalogAlias>
{
    public const string TableName = "FanSubCatalogAliases";

    public void Configure(EntityTypeBuilder<CatalogAlias> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("OwnerId").IsRequired();
        builder.Property<string>("OwnerScope").HasMaxLength(32).IsRequired();
        builder.Property(entity => entity.Name).HasMaxLength(CatalogAlias.MaxNameLength).IsRequired();
        builder.HasIndex("OwnerScope", "OwnerId");
        builder.HasIndex(entity => entity.Name);
    }
}

public sealed class IntellectualPropertyGenreConfiguration : IEntityTypeConfiguration<IntellectualPropertyGenre>
{
    public const string TableName = "FanSubIntellectualPropertyGenres";

    public void Configure(EntityTypeBuilder<IntellectualPropertyGenre> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("IntellectualPropertyId").IsRequired();
        builder.Property<Guid>("GenreId").IsRequired();
        builder.HasIndex("IntellectualPropertyId", "GenreId");
    }
}

public sealed class WorkGenreConfiguration : IEntityTypeConfiguration<WorkGenre>
{
    public const string TableName = "FanSubWorkGenres";

    public void Configure(EntityTypeBuilder<WorkGenre> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("WorkId").IsRequired();
        builder.Property<Guid>("GenreId").IsRequired();
        builder.HasIndex("WorkId", "GenreId");
    }
}

public sealed class ReleaseConfiguration : IEntityTypeConfiguration<Release>
{
    public const string TableName = "FanSubReleases";

    public void Configure(EntityTypeBuilder<Release> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("WorkUnitId").IsRequired();
        builder.Property(entity => entity.Locale).HasMaxLength(16).IsRequired();
        builder.Property(entity => entity.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(entity => entity.Description).HasMaxLength(Release.MaxDescriptionLength).IsRequired();
        builder.HasIndex("WorkUnitId");
        builder.HasIndex(entity => entity.Locale);
    }
}

public sealed class ReleaseArchiveRecordConfiguration : IEntityTypeConfiguration<ReleaseArchiveRecord>
{
    public const string TableName = "FanSubReleaseArchiveRecords";

    public void Configure(EntityTypeBuilder<ReleaseArchiveRecord> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property(entity => entity.FileId).IsRequired();
        builder.Property(entity => entity.ManifestJson).HasMaxLength(ReleaseArchiveRecord.MaxManifestJsonLength).IsRequired();
    }
}

public sealed class ReleasePageConfiguration : IEntityTypeConfiguration<ReleasePage>
{
    public const string TableName = "FanSubReleasePages";

    public void Configure(EntityTypeBuilder<ReleasePage> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("ReleaseId").IsRequired();
        builder.Property<long>("ReleaseVersion").IsRequired();
        builder.Property(entity => entity.ImageId).IsRequired();
        builder.Property(entity => entity.FileName).HasMaxLength(200).IsRequired();
        builder.Property(entity => entity.Position).IsRequired();
        builder.HasIndex("ReleaseId", "ReleaseVersion", nameof(ReleasePage.Position));
    }
}

public sealed class ReleaseDeliveryItemConfiguration : IEntityTypeConfiguration<ReleaseDeliveryItem>
{
    public void Configure(EntityTypeBuilder<ReleaseDeliveryItem> builder)
    {
        builder.ToTable("FanSubReleaseDeliveryItems");
        builder.HasVersionedKey();
        builder.Property<Guid>("ReleaseId").IsRequired();
        builder.Property<long>("ReleaseVersion").IsRequired();
        builder.Property(item => item.Kind).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(item => item.Name).HasMaxLength(ReleaseDeliveryItem.MaxNameLength).IsRequired();
        builder.Property(item => item.Address).HasMaxLength(ReleaseDeliveryItem.MaxAddressLength);
        builder.HasIndex("ReleaseId", "ReleaseVersion");
    }
}

public sealed class ReleaseChecklistItemConfiguration : IEntityTypeConfiguration<ReleaseChecklistItem>
{
    public const string TableName = "FanSubReleaseChecklistItems";

    public void Configure(EntityTypeBuilder<ReleaseChecklistItem> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("ReleaseId").IsRequired();
        builder.Property<long>("ReleaseVersion").IsRequired();
        builder.Property(entity => entity.Text).HasMaxLength(ReleaseChecklistItem.MaxTextLength).IsRequired();
        builder.Property(entity => entity.Locale).HasMaxLength(16).IsRequired();
        builder.HasIndex("ReleaseId", "ReleaseVersion");
    }
}

public sealed class ReleaseCreditConfiguration : IEntityTypeConfiguration<ReleaseCredit>
{
    public const string TableName = "FanSubReleaseCredits";

    public void Configure(EntityTypeBuilder<ReleaseCredit> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("ReleaseId").IsRequired();
        builder.Property<long>("ReleaseVersion").IsRequired();
        builder.Property<Guid>("OwnerId").IsRequired();
        builder.Property<string>("OwnerScope").HasMaxLength(32).IsRequired();
        builder.Property<Guid?>("AccountId");
        builder.Property(entity => entity.PersonName).HasMaxLength(ReleaseCredit.MaxPersonNameLength).IsRequired();
        builder.Property(entity => entity.Position).HasMaxLength(ReleaseCredit.MaxPositionLength).IsRequired();
        builder.HasIndex("ReleaseId", "ReleaseVersion");
        builder.HasIndex("OwnerId", "OwnerScope");
        builder.HasIndex("AccountId");
    }
}

public sealed class ReleaseTeamMembershipConfiguration : IEntityTypeConfiguration<ReleaseTeamMembership>
{
    public const string TableName = "FanSubReleaseTeamMemberships";

    public void Configure(EntityTypeBuilder<ReleaseTeamMembership> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("ReleaseId").IsRequired();
        builder.Property<long>("ReleaseVersion").IsRequired();
        builder.Property<Guid>("TeamId").IsRequired();
        builder.Property<long>("TeamVersion").IsRequired();
        builder.HasIndex("ReleaseId", "ReleaseVersion");
        builder.HasIndex("TeamId", "TeamVersion");
    }
}

public sealed class WorkTeamAssignmentConfiguration : IEntityTypeConfiguration<WorkTeamAssignment>
{
    public const string TableName = "FanSubWorkTeamAssignments";

    public void Configure(EntityTypeBuilder<WorkTeamAssignment> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("WorkId").IsRequired();
        builder.Property<Guid>("TeamId").IsRequired();
        builder.HasIndex("WorkId");
        builder.HasIndex("TeamId");
    }
}

public sealed class FanSubTeamRegistrationRequestConfiguration
    : IEntityTypeConfiguration<FanSubTeamRegistrationRequest>
{
    public const string TableName = "FanSubTeamRegistrationRequests";

    public void Configure(EntityTypeBuilder<FanSubTeamRegistrationRequest> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("TeamId").IsRequired();
        builder.Property<long>("TeamVersion").IsRequired();
        builder.Property(entity => entity.SubmittedBy).IsRequired();
        builder.Property(entity => entity.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property<Guid?>("ReviewedBy").IsRequired(false);
        builder.Property<DateTimeOffset?>("ReviewedAt").IsRequired(false);
        builder.Property<string?>("DecisionNote")
            .HasMaxLength(FanSubTeamRegistrationRequest.MaxDecisionNoteLength);
        builder.HasIndex("TeamId", "TeamVersion");
    }
}

public sealed class FanSubTeamMemberAccountLinkConfiguration
    : IEntityTypeConfiguration<FanSubTeamMemberAccountLink>
{
    public const string TableName = "FanSubTeamMemberAccountLinks";

    public void Configure(EntityTypeBuilder<FanSubTeamMemberAccountLink> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("TeamId").IsRequired();
        builder.Property<long>("TeamVersion").IsRequired();
        builder.Property<int>("MemberIndex").IsRequired();
        builder.Property<Guid>("AccountId").IsRequired();
        builder.Property(entity => entity.RequestedBy).IsRequired();
        builder.Property(entity => entity.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property<Guid?>("ReviewedBy").IsRequired(false);
        builder.Property<DateTimeOffset?>("ReviewedAt").IsRequired(false);
        builder.Property<string?>("DecisionNote")
            .HasMaxLength(FanSubTeamMemberAccountLink.MaxDecisionNoteLength);
        builder.Property<Guid?>("RemovalRequestedBy").IsRequired(false);
        builder.Property<DateTimeOffset?>("RemovalRequestedAt").IsRequired(false);
        builder.HasIndex("TeamId", "TeamVersion", "MemberIndex");
        builder.HasIndex("AccountId");
    }
}

public sealed class FanSubReleaseSubmissionConfiguration
    : IEntityTypeConfiguration<FanSubReleaseSubmission>
{
    public const string TableName = "FanSubReleaseSubmissions";

    public void Configure(EntityTypeBuilder<FanSubReleaseSubmission> builder)
    {
        builder.ToTable(TableName);
        builder.HasVersionedKey();
        builder.Property<Guid>("ReleaseId").IsRequired();
        builder.Property<long>("ReleaseVersion").IsRequired();
        builder.Property<Guid>("SubmitterTeamId").IsRequired();
        builder.Property(entity => entity.SubmittedBy).IsRequired();
        builder.Property(entity => entity.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property<Guid?>("ReviewedBy").IsRequired(false);
        builder.Property<DateTimeOffset?>("ReviewedAt").IsRequired(false);
        builder.Property<string?>("DecisionNote")
            .HasMaxLength(FanSubReleaseSubmission.MaxDecisionNoteLength)
            .IsRequired(false);
        builder.HasIndex("ReleaseId", "ReleaseVersion");
        builder.HasIndex("SubmitterTeamId");
    }
}

