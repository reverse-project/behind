using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261222062807_AddWorkGroups : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "WorkGroupId",
            table: "FanSubWorkUnits",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "FanSubWorkGroups",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Position = table.Column<int>(type: "INTEGER", nullable: false),
                WorkId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubWorkGroups", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubWorkGroups_WorkId_Position",
            table: "FanSubWorkGroups",
            columns: new[] { "WorkId", "Position" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubWorkGroups");

        migrationBuilder.DropColumn(
            name: "WorkGroupId",
            table: "FanSubWorkUnits");
    }
}
