using Behind.FanSub.Database.Postgres;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Postgres.Migrations;

[DbContext(typeof(FanSubContextPostgres))]
[Migration("20261220195505_AddIntellectualPropertyHeaderImage")]
public partial class _20261220195505_AddIntellectualPropertyHeaderImage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "HeaderImageId",
            table: "FanSubIntellectualProperties",
            type: "uuid",
            nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "HeaderImageId",
            table: "FanSubIntellectualProperties");
    }
}
