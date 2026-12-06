using System;
using Behind.Operator.Database.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

#nullable disable

namespace Behind.Operator.Database.Sqlite.Migrations;

[DbContext(typeof(OperatorContextSqlite))]
[Migration("20261205172714_CreateOperatorEntities")]
partial class _20261205172714_CreateOperatorEntities
{
    protected override void BuildTargetModel(ModelBuilder modelBuilder)
    {
#pragma warning disable 612, 618
        modelBuilder.HasAnnotation("ProductVersion", "11.0.0-rc.3.26522.148");

        modelBuilder.Entity("Behind.Common.Database.ActiveVersion", b =>
            {
                b.Property<string>("EntityType")
                    .HasMaxLength(100)
                    .HasColumnType("TEXT");

                b.Property<string>("EntityKey")
                    .HasMaxLength(100)
                    .HasColumnType("TEXT");

                b.Property<long>("Version")
                    .HasColumnType("INTEGER");

                b.HasKey("EntityType", "EntityKey");

                b.ToTable("ActiveVersions", t =>
                    {
                        t.ExcludeFromMigrations();
                    });
            });

        modelBuilder.Entity("Behind.Operator.Database.OperatorEntityRecord", b =>
            {
                b.Property<Guid>("Key")
                    .HasColumnType("TEXT");

                b.Property<long>("Version")
                    .HasColumnType("INTEGER");

                b.Property<string>("Document")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("DocumentJson");

                b.HasKey("Key", "Version");

                b.ToTable("OperatorEntities");
            });

        modelBuilder.Entity("Behind.Operator.Database.OperatorGraphRecord", b =>
            {
                b.Property<Guid>("Key")
                    .HasColumnType("TEXT");

                b.Property<long>("Version")
                    .HasColumnType("INTEGER");

                b.Property<string>("Document")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("DocumentJson");

                b.HasKey("Key", "Version");

                b.ToTable("OperatorGraphs");
            });

        modelBuilder.Entity("Behind.Operator.Database.OperatorRunRecord", b =>
            {
                b.Property<Guid>("Key")
                    .HasColumnType("TEXT");

                b.Property<long>("Version")
                    .HasColumnType("INTEGER");

                b.Property<Guid>("GraphKey")
                    .HasColumnType("TEXT");

                b.Property<long>("GraphVersion")
                    .HasColumnType("INTEGER");

                b.Property<string>("State")
                    .IsRequired()
                    .HasColumnType("TEXT")
                    .HasColumnName("StateJson");

                b.HasKey("Key", "Version");

                b.HasIndex("GraphKey", "GraphVersion");

                b.ToTable("OperatorRuns");
            });

        modelBuilder.Entity("Behind.Operator.Database.OperatorRunRecord", b =>
            {
                b.HasOne("Behind.Operator.Database.OperatorGraphRecord", null)
                    .WithMany()
                    .HasForeignKey("GraphKey", "GraphVersion")
                    .OnDelete(DeleteBehavior.ClientNoAction)
                    .IsRequired();
            });
#pragma warning restore 612, 618
    }
}
