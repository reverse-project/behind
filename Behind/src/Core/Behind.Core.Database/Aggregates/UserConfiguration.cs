using Behind.Common.Database;
using Behind.Core.Database.DataTransferObjects;
using Behind.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Behind.Core.Database.Aggregates;

public sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.UseTpcMappingStrategy();

        builder.Property<Guid>("Id").ValueGeneratedOnAdd();
        builder.HasKey("Id");

        builder.Ignore(u => u.Roles);
    }

    public static void ApplyHumanUser(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<HumanUser>(builder =>
        {
            builder.Property(h => h.DisplayName).HasMaxLength(DisplayNameExtensions.MaxLength).IsRequired();
            builder.Property(h => h.HideEmail).HasDefaultValue(true);
            builder.Property<Guid?>("ProfilePictureId");
            builder.Property<Guid?>("PendingParentId").IsSensible();
            builder.Property<Guid?>("PendingLinkRequestId").IsSensible();
            builder.HasIndex(h => h.DisplayName);
        });

    public static void ApplyServiceUser(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ServiceUser>(builder =>
        {
            builder.ToView("ServiceUsers");
            builder.Property(user => user.Name).HasMaxLength(ServiceUser.MaxNameLength).IsRequired();
            builder.Property(user => user.ApiKeyHash).HasMaxLength(64).IsRequired();
            builder.Property(user => user.Enabled).IsRequired();
            builder.Property<long>("Version").IsRequired();
        });

    public static void ApplyServiceUserVersions(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<ServiceUserVersion>(builder =>
        {
            builder.ToTable("ServiceUserVersions");
            builder.HasVersionedKey();
            builder.Property(version => version.Name).HasMaxLength(ServiceUser.MaxNameLength).IsRequired();
            builder.Property(version => version.ApiKeyHash).HasMaxLength(64).IsRequired();
            builder.Property(version => version.Enabled).IsRequired();
            builder.HasIndex(version => version.Name);
        });

    public static void ApplyUserAccess(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity("UserGrants", ug =>
        {
            ug.Property<Guid>("UserId");
            ug.Property<Guid>("GrantId");

            ug.HasKey("UserId", "GrantId");

            ug.HasOne(typeof(User))
                .WithMany()
                .HasForeignKey("UserId")
                .OnDelete(DeleteBehavior.Cascade);

            ug.HasOne(typeof(Grant))
                .WithMany()
                .HasForeignKey("GrantId")
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity("UserRestrictions", ur =>
        {
            ur.Property<Guid>("UserId");
            ur.Property<Guid>("RestrictionId");

            ur.HasKey("UserId", "RestrictionId");

            ur.HasOne(typeof(User))
                .WithMany()
                .HasForeignKey("UserId")
                .OnDelete(DeleteBehavior.Cascade);

            ur.HasOne(typeof(Restriction))
                .WithMany()
                .HasForeignKey("RestrictionId")
                .OnDelete(DeleteBehavior.Cascade);
        });
    }

    public static void ApplyUserSettings(ModelBuilder modelBuilder) =>
        modelBuilder.Entity(UserSettingStore.Table, us =>
        {
            us.Property<Guid>(UserSettingStore.UserId);
            us.Property<string>(UserSettingStore.Key).HasMaxLength(UserSettingKeys.MaxKeyLength);
            us.Property<string>(UserSettingStore.Value).HasMaxLength(UserSettingKeys.MaxValueLength).IsRequired();

            us.HasKey(UserSettingStore.UserId, UserSettingStore.Key);

            us.HasOne(typeof(HumanUser))
                .WithMany()
                .HasForeignKey(UserSettingStore.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

    public static void ApplyUserApprovals(ModelBuilder modelBuilder) =>
        modelBuilder.Entity(UserApprovalStore.Table, approval =>
        {
            approval.Property<Guid>(UserApprovalStore.UserId);

            approval.HasKey(UserApprovalStore.UserId);

            approval.HasOne(typeof(HumanUser))
                .WithMany()
                .HasForeignKey(UserApprovalStore.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

    public static void ApplyUserRoles(ModelBuilder modelBuilder) =>
        modelBuilder.Entity("UserRoles", ur =>
        {
            ur.Property<Guid>("RoleId");
            ur.Property<Guid>("UserId");
            ur.Property<bool>("IsManuallyAssigned").HasDefaultValue(true);

            ur.HasKey("RoleId", "UserId");

            ur.HasOne(typeof(Role))
                .WithMany()
                .HasForeignKey("RoleId")
                .OnDelete(DeleteBehavior.Cascade);

            ur.HasOne(typeof(User))
                .WithMany()
                .HasForeignKey("UserId")
                .OnDelete(DeleteBehavior.Cascade);
        });

    public static void ApplyOidcPersistence(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity("OidcAccountBindings", binding =>
        {
            binding.Property<string>("ProviderDigest").HasMaxLength(64).IsRequired();
            binding.Property<string>("IssuerDigest").HasMaxLength(64).IsRequired();
            binding.Property<string>("SubjectDigest").HasMaxLength(64).IsRequired();
            binding.Property<Guid>("UserId");

            binding.HasKey("ProviderDigest", "IssuerDigest", "SubjectDigest");
            binding.HasIndex("UserId");

            binding.HasOne(typeof(HumanUser))
                .WithMany()
                .HasForeignKey("UserId")
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity("OidcRoleOwnerships", ownership =>
        {
            ownership.Property<string>("ProviderDigest").HasMaxLength(64).IsRequired();
            ownership.Property<Guid>("UserId");
            ownership.Property<Guid>("RoleId");

            ownership.HasKey("ProviderDigest", "UserId", "RoleId");
            ownership.HasIndex("UserId", "RoleId");

            ownership.HasOne(typeof(HumanUser))
                .WithMany()
                .HasForeignKey("UserId")
                .OnDelete(DeleteBehavior.Cascade);

            ownership.HasOne(typeof(UserRole))
                .WithMany()
                .HasForeignKey("RoleId")
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}