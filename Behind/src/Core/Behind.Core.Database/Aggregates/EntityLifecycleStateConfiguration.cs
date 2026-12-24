using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Core.Database.Aggregates;

public sealed class EntityLifecycleStateConfiguration : IEntityTypeConfiguration<EntityLifecycleState>
{
    public void Configure(EntityTypeBuilder<EntityLifecycleState> builder)
    {
        builder.HasKey(state => new { state.EntityName, state.EntityKey });
        builder.Property(state => state.Generation).IsConcurrencyToken();
        builder.Property(state => state.EntityName).HasMaxLength(100);
        builder.Property(state => state.EntityKey).HasMaxLength(255);
    }
}
