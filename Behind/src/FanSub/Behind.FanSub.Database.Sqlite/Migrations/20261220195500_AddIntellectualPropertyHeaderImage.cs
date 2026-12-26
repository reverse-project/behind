using Behind.FanSub.Database.Sqlite;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Sqlite.Migrations;

[DbContext(typeof(FanSubContextSqlite))]
[Migration("20261220195500_AddIntellectualPropertyHeaderImage")]
public partial class _20261220195500_AddIntellectualPropertyHeaderImage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "HeaderImageId",
            table: "FanSubIntellectualProperties",
            type: "TEXT",
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "HeaderImageId",
            table: "FanSubIntellectualProperties");
    }
}
