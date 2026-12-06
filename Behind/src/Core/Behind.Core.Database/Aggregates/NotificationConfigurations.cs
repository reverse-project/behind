using Behind.Common.Database;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Core.Database.Aggregates;

public sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> builder)
    {
        builder.ToTable("Notifications");
        builder.HasVersionedKey();
        builder.Property(item => item.ModuleKey).HasMaxLength(Notification.ModuleKeyMaxLength).IsRequired();
        builder.Property(item => item.EventKey).HasMaxLength(Notification.EventKeyMaxLength).IsRequired();
        builder.Property(item => item.TitleKey).HasMaxLength(Notification.TitleKeyMaxLength).IsRequired();
        builder.Property(item => item.Link).HasMaxLength(Notification.LinkMaxLength).IsRequired();
        builder.Property(item => item.RequiredGrant).HasMaxLength(Notification.RequiredGrantMaxLength);
        builder.HasIndex(item => item.RecipientId);
    }
}

public sealed class NotificationReceiptConfiguration : IEntityTypeConfiguration<NotificationReceipt>
{
    public void Configure(EntityTypeBuilder<NotificationReceipt> builder)
    {
        builder.ToTable("NotificationReceipts");
        builder.HasVersionedKey();
        builder.HasIndex(nameof(NotificationReceipt.NotificationId), nameof(NotificationReceipt.UserId), VersionedColumns.Version).IsUnique();
        builder.HasIndex(item => item.UserId);
    }
}
