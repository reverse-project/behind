using Behind.Common.Database;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Core.Database.Aggregates;

public sealed class PrivateMessageEmailDeliveryConfiguration : IEntityTypeConfiguration<PrivateMessageEmailDelivery>
{
    public const string ConversationIdProperty = "ConversationId";
    public const string MessageIdProperty = "MessageId";
    public const string UserIdProperty = "UserId";

    public void Configure(EntityTypeBuilder<PrivateMessageEmailDelivery> builder)
    {
        builder.ToTable("PrivateMessageEmailDeliveries");
        builder.HasVersionedKey();
        builder.Property<Guid>(ConversationIdProperty).IsRequired().IsSensible();
        builder.Property<Guid>(MessageIdProperty).IsRequired().IsSensible();
        builder.Property<Guid>(UserIdProperty).IsRequired().IsSensible();
        builder.Property(delivery => delivery.Email).HasMaxLength(320).IsRequired();
        builder.Property(delivery => delivery.Status).HasMaxLength(16).IsRequired();
        builder.HasIndex(MessageIdProperty);
        builder.HasIndex(delivery => delivery.Status);
    }
}
