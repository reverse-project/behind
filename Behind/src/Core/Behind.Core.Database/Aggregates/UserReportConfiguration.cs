using Behind.Common.Database;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Core.Database.Aggregates;

public sealed class UserReportConfiguration : IEntityTypeConfiguration<UserReport>
{
    public void Configure(EntityTypeBuilder<UserReport> builder)
    {
        builder.ToTable("UserReports");
        builder.HasVersionedKey();
        builder.Property<Guid>("ReporterId").IsRequired().IsSensible();
        builder.Property<Guid>("ConversationId").IsRequired().IsSensible();
        builder.Property<string>("TargetIds").HasMaxLength(UserReport.MaxTargets * 37).IsRequired().IsSensible();
        builder.Property<string>("SourceType").HasMaxLength(40).IsRequired();
        builder.Property<Guid>("SourceId").IsRequired().IsSensible();
        builder.Property<Guid?>("SourceAuthorId").IsSensible();
        builder.Property<Guid?>("ResolvedById");
        builder.Property(report => report.Reason).HasMaxLength(UserReport.MaxReasonLength).IsRequired();
        builder.Property(report => report.EvidenceContent).HasMaxLength(UserReport.MaxEvidenceLength).IsRequired();
        builder.Property(report => report.Status).HasMaxLength(16).IsRequired();
        builder.Property(report => report.Resolution).HasMaxLength(16).IsRequired();
        builder.Property(report => report.ReporterMessage).HasMaxLength(UserReport.MaxReasonLength).IsRequired();
        builder.Property(report => report.ReportedEmail).HasMaxLength(UserReport.MaxReasonLength).IsRequired();
        builder.HasIndex("ReporterId");
        builder.HasIndex("ConversationId");
        builder.HasIndex(report => report.Status);
    }
}

public sealed class ReportEmailDeliveryConfiguration : IEntityTypeConfiguration<ReportEmailDelivery>
{
    public const string ReportIdProperty = "ReportId";
    public const string UserIdProperty = "UserId";

    public void Configure(EntityTypeBuilder<ReportEmailDelivery> builder)
    {
        builder.ToTable("ReportEmailDeliveries");
        builder.HasVersionedKey();
        builder.Property<Guid>(ReportIdProperty).IsRequired().IsSensible();
        builder.Property<Guid>(UserIdProperty).IsRequired().IsSensible();
        builder.Property(delivery => delivery.Email).HasMaxLength(320).IsRequired();
        builder.Property(delivery => delivery.Body).HasMaxLength(UserReport.MaxReasonLength).IsRequired();
        builder.Property(delivery => delivery.Status).HasMaxLength(16).IsRequired();
        builder.HasIndex(ReportIdProperty);
    }
}
