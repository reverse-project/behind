using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Behind.FanSub.Database.Sqlite.Migrations;

/// <inheritdoc />
public partial class _20261222190832_AddReleaseDeliveryItems : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "FanSubReleaseDeliveryItems",
            columns: table => new
            {
                Key = table.Column<Guid>(type: "TEXT", nullable: false),
                Version = table.Column<long>(type: "INTEGER", nullable: false),
                Kind = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                FileId = table.Column<Guid>(type: "TEXT", nullable: true),
                Address = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                ReleaseId = table.Column<Guid>(type: "TEXT", nullable: false),
                ReleaseVersion = table.Column<long>(type: "INTEGER", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_FanSubReleaseDeliveryItems", x => new { x.Key, x.Version });
            });

        migrationBuilder.CreateIndex(
            name: "IX_FanSubReleaseDeliveryItems_ReleaseId_ReleaseVersion",
            table: "FanSubReleaseDeliveryItems",
            columns: new[] { "ReleaseId", "ReleaseVersion" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "FanSubReleaseDeliveryItems");
    }
}
