using Behind.Common.Database;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Core.Database.Aggregates;

public sealed class ChatMessageConfiguration : IEntityTypeConfiguration<ChatMessage>
{
    public const string AuthorIdProperty = "AuthorId";
    public const string ReplyToIdProperty = "ReplyToId";

    public void Configure(EntityTypeBuilder<ChatMessage> builder)
    {
        builder.ToTable("ChatMessages");
        builder.HasVersionedKey();
        builder.Property<Guid>(AuthorIdProperty).IsRequired();
        builder.Property<Guid?>(ReplyToIdProperty).IsRequired(false);
        builder.Property(message => message.Text).HasMaxLength(ChatMessage.MaxTextLength).IsRequired();
        builder.Property(message => message.IsAnonymous).HasDefaultValue(false);
        builder.HasIndex(AuthorIdProperty);
        builder.HasIndex(ReplyToIdProperty);
    }
}
