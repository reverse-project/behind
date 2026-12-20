using Behind.Common.Database;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Core.Database.Aggregates;

public static class PrivateMessagingProperties
{
    public const string SenderId = "SenderId";
    public const string ConversationId = "ConversationId";
    public const string RecipientId = "RecipientId";
    public const string AuthorId = "AuthorId";
    public const string ReplyToId = "ReplyToId";
    public const string PrivateRecipientId = "PrivateRecipientId";
    public const string UserId = "UserId";
    public const string MessageId = "MessageId";
    public const string BlockedUserId = "BlockedUserId";
}

public sealed class PrivateConversationConfiguration : IEntityTypeConfiguration<PrivateConversation>
{
    public void Configure(EntityTypeBuilder<PrivateConversation> builder)
    {
        builder.ToTable("PrivateConversations");
        builder.HasVersionedKey();
        builder.Property(x => x.Subject).HasMaxLength(200).IsRequired();
        builder.Property<Guid>(PrivateMessagingProperties.SenderId).IsRequired().IsSensible();
        builder.HasIndex(PrivateMessagingProperties.SenderId);
    }
}

public sealed class PrivateConversationRecipientConfiguration : IEntityTypeConfiguration<PrivateConversationRecipient>
{
    public void Configure(EntityTypeBuilder<PrivateConversationRecipient> builder)
    {
        builder.ToTable("PrivateConversationRecipients");
        builder.HasVersionedKey();
        builder.Property<Guid>(PrivateMessagingProperties.ConversationId).IsRequired().IsSensible();
        builder.Property<Guid>(PrivateMessagingProperties.RecipientId).IsRequired().IsSensible();
        builder.HasIndex(PrivateMessagingProperties.ConversationId, PrivateMessagingProperties.RecipientId,
            nameof(PrivateConversationRecipient.IsRole), VersionedColumns.Version).IsUnique();
        builder.HasIndex(PrivateMessagingProperties.RecipientId);
    }
}

public sealed class PrivateMessageConfiguration : IEntityTypeConfiguration<PrivateMessage>
{
    public void Configure(EntityTypeBuilder<PrivateMessage> builder)
    {
        builder.ToTable("PrivateMessages");
        builder.HasVersionedKey();
        builder.Property(x => x.Content).HasMaxLength(100000).IsRequired();
        builder.Property<Guid>(PrivateMessagingProperties.ConversationId).IsRequired().IsSensible();
        builder.Property<Guid>(PrivateMessagingProperties.AuthorId).IsRequired().IsSensible();
        builder.Property<Guid?>(PrivateMessagingProperties.ReplyToId).IsSensible();
        builder.Property<Guid?>(PrivateMessagingProperties.PrivateRecipientId).IsSensible();
        builder.HasIndex(PrivateMessagingProperties.ConversationId);
        builder.HasIndex(PrivateMessagingProperties.ReplyToId);
    }
}

public sealed class PrivateMailboxConfiguration : IEntityTypeConfiguration<PrivateMailbox>
{
    public void Configure(EntityTypeBuilder<PrivateMailbox> builder)
    {
        builder.ToTable("PrivateMailboxes");
        builder.HasVersionedKey();
        builder.Property<Guid>(PrivateMessagingProperties.ConversationId).IsRequired().IsSensible();
        builder.Property<Guid>(PrivateMessagingProperties.UserId).IsRequired().IsSensible();
        builder.HasIndex(PrivateMessagingProperties.ConversationId, PrivateMessagingProperties.UserId, VersionedColumns.Version).IsUnique();
    }
}

public sealed class PrivateMessageReadConfiguration : IEntityTypeConfiguration<PrivateMessageRead>
{
    public void Configure(EntityTypeBuilder<PrivateMessageRead> builder)
    {
        builder.ToTable("PrivateMessageReads");
        builder.HasVersionedKey();
        builder.Property<Guid>(PrivateMessagingProperties.MessageId).IsRequired().IsSensible();
        builder.Property<Guid>(PrivateMessagingProperties.UserId).IsRequired().IsSensible();
        builder.HasIndex(PrivateMessagingProperties.MessageId, PrivateMessagingProperties.UserId, VersionedColumns.Version).IsUnique();
    }
}

public sealed class PrivateUserBlockConfiguration : IEntityTypeConfiguration<PrivateUserBlock>
{
    public void Configure(EntityTypeBuilder<PrivateUserBlock> builder)
    {
        builder.ToTable("PrivateUserBlocks");
        builder.HasVersionedKey();
        builder.Property<Guid>(PrivateMessagingProperties.UserId).IsRequired().IsSensible();
        builder.Property<Guid>(PrivateMessagingProperties.BlockedUserId).IsRequired().IsSensible();
        builder.HasIndex(PrivateMessagingProperties.UserId, PrivateMessagingProperties.BlockedUserId, VersionedColumns.Version).IsUnique();
    }
}
