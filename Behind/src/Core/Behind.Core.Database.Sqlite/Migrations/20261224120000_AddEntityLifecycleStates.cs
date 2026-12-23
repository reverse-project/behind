using Behind.Core.Database.Sqlite;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Core.Database.Sqlite.Migrations;

[DbContext(typeof(CoreContextSqlite))]
[Migration("20261224120000_AddEntityLifecycleStates")]
public partial class _20261224120000_AddEntityLifecycleStates : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.CreateTable(
            name: "EntityLifecycleStates",
            columns: table => new
            {
                EntityName = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                EntityKey = table.Column<string>(type: "TEXT", maxLength: 255, nullable: false),
                Generation = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table => table.PrimaryKey(
                "PK_EntityLifecycleStates",
                x => new { x.EntityName, x.EntityKey }));

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "EntityLifecycleStates");
}
