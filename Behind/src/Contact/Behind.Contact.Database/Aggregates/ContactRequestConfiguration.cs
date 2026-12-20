using Behind.Common.Database;
using Behind.Contact.Domain;
using Behind.Contact.Database.Converters;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Contact.Database.Aggregates;

public sealed class ContactRequestConfiguration : IEntityTypeConfiguration<ContactRequest>
{
    public void Configure(EntityTypeBuilder<ContactRequest> builder)
    {
        builder.ToTable("ContactRequests");
        builder.HasVersionedKey();
        builder.Ignore(x => x.Form);
        builder.Property<Guid>("FormId").IsRequired();
        builder.Property<Guid?>("ReadBy").IsRequired(false);
        builder.Property(x => x.FormName).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Recipient).HasMaxLength(320).IsRequired();
        builder.Property(x => x.Name).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Email).HasMaxLength(320).IsRequired();
        builder.Property(x => x.Subject).HasMaxLength(200).IsRequired();
        builder.Property(x => x.Message).HasMaxLength(10000).IsRequired();
        builder.Property(x => x.Fields)
            .HasColumnName("FieldsJson")
            .HasConversion(new ContactJsonValueConverter<ContactFieldValues, ContactValue>())
            .IsRequired();
        builder.Property(x => x.DeliveryStatus)
            .HasMaxLength(20)
            .HasConversion(new ContactStringEnumValueConverter<ContactDeliveryStatus>())
            .IsRequired();
    }
}
