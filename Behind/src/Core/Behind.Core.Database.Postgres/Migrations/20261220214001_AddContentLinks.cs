using Behind.Core.Database.Postgres;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Core.Database.Postgres.Migrations;

[DbContext(typeof(CoreContextPostgres))]
[Migration("20261220214001_AddContentLinks")]
public partial class _20261220214001_AddContentLinks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ContentLinks",
            columns: table => new
            {
                OwnerModuleKey = table.Column<string>(
                    type: "character varying(128)", maxLength: 128, nullable: false),
                OwnerResourceKind = table.Column<string>(
                    type: "character varying(128)", maxLength: 128, nullable: false),
                OwnerResourceId = table.Column<Guid>(type: "uuid", nullable: false),
                TargetModuleKey = table.Column<string>(
                    type: "character varying(128)", maxLength: 128, nullable: false),
                TargetResourceKind = table.Column<string>(
                    type: "character varying(128)", maxLength: 128, nullable: false),
                TargetResourceId = table.Column<Guid>(type: "uuid", nullable: false),
                TargetVersion = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey(
                    "PK_ContentLinks",
                    x => new
                    {
                        x.OwnerModuleKey,
                        x.OwnerResourceKind,
                        x.OwnerResourceId,
                        x.TargetModuleKey,
                        x.TargetResourceKind,
                        x.TargetResourceId,
                        x.TargetVersion
                    });
            });

        migrationBuilder.CreateIndex(
            name: "IX_ContentLinks_Target",
            table: "ContentLinks",
            columns: new[]
            {
                "TargetModuleKey",
                "TargetResourceKind",
                "TargetResourceId",
                "TargetVersion"
            });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "ContentLinks");
}
