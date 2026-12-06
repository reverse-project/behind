using System;
using Behind.Operator.Database.Postgres;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Behind.Operator.Database.Postgres.Migrations;

[DbContext(typeof(OperatorContextPostgres))]
[Migration("20261205172717_CreateOperatorEntities")]
partial class _20261205172717_CreateOperatorEntities
{
    protected override void BuildTargetModel(ModelBuilder modelBuilder)
    {
#pragma warning disable 612, 618
        modelBuilder
            .HasAnnotation("ProductVersion", "11.0.0-rc.3.26522.148")
            .HasAnnotation("Relational:MaxIdentifierLength", 63);

        NpgsqlModelBuilderExtensions.UseIdentityByDefaultColumns(modelBuilder);

        modelBuilder.Entity("Behind.Common.Database.ActiveVersion", b =>
            {
                b.Property<string>("EntityType")
                    .HasMaxLength(100)
                    .HasColumnType("character varying(100)");

                b.Property<string>("EntityKey")
                    .HasMaxLength(100)
                    .HasColumnType("character varying(100)");

                b.Property<long>("Version")
                    .HasColumnType("bigint");

                b.HasKey("EntityType", "EntityKey");

                b.ToTable("ActiveVersions", t =>
                    {
                        t.ExcludeFromMigrations();
                    });
            });

        modelBuilder.Entity("Behind.Operator.Database.OperatorEntityRecord", b =>
            {
                b.Property<Guid>("Key")
                    .HasColumnType("uuid");

                b.Property<long>("Version")
                    .HasColumnType("bigint");

                b.Property<string>("Document")
                    .IsRequired()
                    .HasColumnType("text")
                    .HasColumnName("DocumentJson");

                b.HasKey("Key", "Version");

                b.ToTable("OperatorEntities");
            });

        modelBuilder.Entity("Behind.Operator.Database.OperatorGraphRecord", b =>
            {
                b.Property<Guid>("Key")
                    .HasColumnType("uuid");

                b.Property<long>("Version")
                    .HasColumnType("bigint");

                b.Property<string>("Document")
                    .IsRequired()
                    .HasColumnType("text")
                    .HasColumnName("DocumentJson");

                b.HasKey("Key", "Version");

                b.ToTable("OperatorGraphs");
            });

        modelBuilder.Entity("Behind.Operator.Database.OperatorRunRecord", b =>
            {
                b.Property<Guid>("Key")
                    .HasColumnType("uuid");

                b.Property<long>("Version")
                    .HasColumnType("bigint");

                b.Property<Guid>("GraphKey")
                    .HasColumnType("uuid");

                b.Property<long>("GraphVersion")
                    .HasColumnType("bigint");

                b.Property<string>("State")
                    .IsRequired()
                    .HasColumnType("text")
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
