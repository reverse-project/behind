using Behind.Core.Database.Postgres;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Core.Database.Postgres.Migrations;

[DbContext(typeof(CoreContextPostgres))]
[Migration("20261224120001_AddEntityLifecycleStates")]
public partial class _20261224120001_AddEntityLifecycleStates : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.CreateTable(
            name: "EntityLifecycleStates",
            columns: table => new
            {
                EntityName = table.Column<string>(
                    type: "character varying(100)", maxLength: 100, nullable: false),
                EntityKey = table.Column<string>(
                    type: "character varying(255)", maxLength: 255, nullable: false),
                Generation = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table => table.PrimaryKey(
                "PK_EntityLifecycleStates",
                x => new { x.EntityName, x.EntityKey }));

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "EntityLifecycleStates");
}
