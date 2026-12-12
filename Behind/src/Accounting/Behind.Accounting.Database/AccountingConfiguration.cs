using Behind.Common.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Accounting.Database;

public sealed class FamilySpaceConfiguration : IEntityTypeConfiguration<FamilySpaceRow>
{
    public void Configure(EntityTypeBuilder<FamilySpaceRow> builder)
    {
        builder.ToTable("AccountingFamilySpaces");
        builder.HasVersionedKey();
        builder.Property(row => row.Name).IsRequired();
        builder.HasIndex(row => row.OwnerId);
    }
}

public sealed class FamilyPermissionConfiguration : IEntityTypeConfiguration<FamilyPermissionRow>
{
    public void Configure(EntityTypeBuilder<FamilyPermissionRow> builder)
    {
        builder.ToTable("AccountingFamilyPermissions");
        builder.HasVersionedKey();
        builder.HasIndex(nameof(FamilyPermissionRow.FamilySpaceId), nameof(FamilyPermissionRow.UserId), VersionedColumns.Version)
            .IsUnique();
    }
}
