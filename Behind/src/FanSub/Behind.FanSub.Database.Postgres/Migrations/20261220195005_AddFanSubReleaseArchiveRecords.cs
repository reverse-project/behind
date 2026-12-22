using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Postgres.Migrations;

/// <inheritdoc />
public partial class _20261220195005_AddFanSubReleaseArchiveRecords : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubReleaseArchiveRecords",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "uuid", nullable: false),
                Version = table.Column<long>(type: "bigint", nullable: false),
                FileId = table.Column<Guid>(type: "uuid", nullable: false),
                ManifestJson = table.Column<string>(type: "character varying(1000000)", maxLength: 1000000, nullable: false)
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
