using Behind.Core.Database.Sqlite;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Core.Database.Sqlite.Migrations;

[DbContext(typeof(CoreContextSqlite))]
[Migration("20261220215000_AddNewsThanks")]
public partial class _20261220215000_AddNewsThanks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "NewsThanks",
            columns: table => new
            {
                NewsId = table.Column<Guid>(type: "TEXT", nullable: false),
                ReleaseId = table.Column<Guid>(type: "TEXT", nullable: false),
                ReleaseVersion = table.Column<long>(type: "INTEGER", nullable: false),
                UserId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table => table.PrimaryKey(
                "PK_NewsThanks",
                x => new { x.NewsId, x.ReleaseId, x.ReleaseVersion, x.UserId }));

        migrationBuilder.CreateIndex(
            name: "IX_NewsThanks_Release",
            table: "NewsThanks",
            columns: new[] { "ReleaseId", "ReleaseVersion", "NewsId" });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "NewsThanks");
}
