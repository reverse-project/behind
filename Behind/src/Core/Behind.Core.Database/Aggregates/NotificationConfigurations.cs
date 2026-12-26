using Behind.Common.Database;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Core.Database.Aggregates;

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public const string RecipientIdProperty = "RecipientId";

    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications");
        builder.HasVersionedKey();
        builder.Property(item => item.ModuleKey).HasMaxLength(Notification.ModuleKeyMaxLength).IsRequired();
        builder.Property(item => item.EventKey).HasMaxLength(Notification.EventKeyMaxLength).IsRequired();
        builder.Property(item => item.TitleKey).HasMaxLength(Notification.TitleKeyMaxLength).IsRequired();
        builder.Property(item => item.Link).HasMaxLength(Notification.LinkMaxLength).IsRequired();
        builder.Property(item => item.RequiredGrant).HasMaxLength(Notification.RequiredGrantMaxLength);
        builder.Property<Guid?>(RecipientIdProperty).IsRequired(false).IsSensible();
        builder.HasIndex(RecipientIdProperty);
    }
}

public sealed class NotificationReceiptConfiguration : IEntityTypeConfiguration<NotificationReceipt>
{
    public const string NotificationIdProperty = "NotificationId";
    public const string UserIdProperty = "UserId";

    public void Configure(EntityTypeBuilder<NotificationReceipt> builder)
    {
        builder.ToTable("NotificationReceipts");
        builder.HasVersionedKey();
        builder.Property<Guid>(NotificationIdProperty).IsRequired().IsSensible();
        builder.Property<Guid>(UserIdProperty).IsRequired().IsSensible();
        builder.HasIndex(NotificationIdProperty, UserIdProperty, VersionedColumns.Version).IsUnique();
        builder.HasIndex(UserIdProperty);
    }
}
