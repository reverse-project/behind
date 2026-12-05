using Behind.Common.Database;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Core.Database.Aggregates;

public sealed class WebPushSubscriptionConfiguration : IEntityTypeConfiguration<WebPushSubscription>
{
    public void Configure(EntityTypeBuilder<WebPushSubscription> builder)
    {
        builder.ToTable("WebPushSubscriptions");
        builder.HasVersionedKey();
        builder.Property(subscription => subscription.Endpoint).HasMaxLength(4096).IsRequired();
        builder.Property(subscription => subscription.P256dh).HasMaxLength(128).IsRequired();
        builder.Property(subscription => subscription.Auth).HasMaxLength(128).IsRequired();
        builder.HasIndex(subscription => subscription.UserId);
        builder.HasIndex(subscription => subscription.SessionId);
    }
}

public sealed class WebPushDeliveryConfiguration : IEntityTypeConfiguration<WebPushDelivery>
{
    public void Configure(EntityTypeBuilder<WebPushDelivery> builder)
    {
        builder.ToTable("WebPushDeliveries");
        builder.HasVersionedKey();
        builder.Property(delivery => delivery.Status).HasMaxLength(16).IsRequired();
        builder.HasIndex(delivery => delivery.SubscriptionId);
        builder.HasIndex(delivery => delivery.NotificationId);
    }
}
