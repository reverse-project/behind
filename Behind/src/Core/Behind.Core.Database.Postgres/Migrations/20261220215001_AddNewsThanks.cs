using Behind.Core.Database.Postgres;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.Core.Database.Postgres.Migrations;

[DbContext(typeof(CoreContextPostgres))]
[Migration("20261220215001_AddNewsThanks")]
public partial class _20261220215001_AddNewsThanks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "NewsThanks",
            columns: table => new
            {
                NewsId = table.Column<Guid>(type: "uuid", nullable: false),
                ReleaseId = table.Column<Guid>(type: "uuid", nullable: false),
                ReleaseVersion = table.Column<long>(type: "bigint", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false)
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
