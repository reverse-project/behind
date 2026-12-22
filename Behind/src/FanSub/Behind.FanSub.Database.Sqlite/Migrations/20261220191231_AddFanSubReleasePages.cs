using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261220191231_AddFanSubReleasePages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubReleasePages",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                ImageId = table.Column<Guid>(type: "TEXT", nullable: false),
                FileName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                Position = table.Column<int>(type: "INTEGER", nullable: false),
                ReleaseId = table.Column<Guid>(type: "TEXT", nullable: false),
                ReleaseVersion = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubReleasePages", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubReleasePages_ReleaseId_ReleaseVersion_Position",
            table: "FanSubReleasePages",
            columns: new[] { "ReleaseId", "ReleaseVersion", "Position" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubReleasePages");
    }
}
