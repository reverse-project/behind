using Behind.Common.Database;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Core.Database.Aggregates;

public sealed class WebPushSubscriptionConfiguration : IEntityTypeConfiguration<WebPushSubscription>
{
    public const string UserIdProperty = "UserId";
    public const string SessionIdProperty = "SessionId";

    public void Configure(EntityTypeBuilder<WebPushSubscription> builder)
    {
        builder.ToTable("WebPushSubscriptions");
        builder.HasVersionedKey();
        builder.Property<Guid>(UserIdProperty).IsRequired().IsSensible();
        builder.Property<Guid>(SessionIdProperty).IsRequired().IsSensible();
        builder.Property(subscription => subscription.Endpoint).HasMaxLength(4096).IsRequired();
        builder.Property(subscription => subscription.P256dh).HasMaxLength(128).IsRequired();
        builder.Property(subscription => subscription.Auth).HasMaxLength(128).IsRequired();
        builder.HasIndex(UserIdProperty);
        builder.HasIndex(SessionIdProperty);
    }
}

public sealed class WebPushDeliveryConfiguration : IEntityTypeConfiguration<WebPushDelivery>
{
    public const string NotificationIdProperty = "NotificationId";
    public const string SubscriptionIdProperty = "SubscriptionId";

    public void Configure(EntityTypeBuilder<WebPushDelivery> builder)
    {
        builder.ToTable("WebPushDeliveries");
        builder.HasVersionedKey();
        builder.Property<Guid>(NotificationIdProperty).IsRequired().IsSensible();
        builder.Property<Guid>(SubscriptionIdProperty).IsRequired().IsSensible();
        builder.Property(delivery => delivery.Status).HasMaxLength(16).IsRequired();
        builder.HasIndex(SubscriptionIdProperty);
        builder.HasIndex(NotificationIdProperty);
    }
}
