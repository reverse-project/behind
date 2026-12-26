using Behind.Common.Database;
using Behind.FanSub.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.FanSub.Database.Aggregates;

public sealed class FanSubWorkSubscriptionConfiguration : IEntityTypeConfiguration<FanSubWorkSubscription>
{
    public void Configure(EntityTypeBuilder<FanSubWorkSubscription> builder)
    {
        builder.ToTable("FanSubWorkSubscriptions");
        builder.HasVersionedKey();
        builder.Property<Guid>("UserId").IsRequired().IsSensible();
        builder.Property<Guid>("WorkId").IsRequired();
        builder.Property(item => item.Enabled).IsRequired();
        builder.HasIndex("WorkId", "UserId");
    }
}
