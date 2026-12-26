using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261220195001_AddFanSubReleaseArchiveRecords : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubReleaseArchiveRecords",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                FileId = table.Column<Guid>(type: "TEXT", nullable: false),
                ManifestJson = table.Column<string>(type: "TEXT", maxLength: 1000000, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubReleaseArchiveRecords", x => new { x.Key, x.Version });
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubReleaseArchiveRecords");
    }
}
